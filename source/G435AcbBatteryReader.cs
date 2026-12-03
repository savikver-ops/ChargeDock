using System.Diagnostics;
using System.IO;
using HidSharp;

namespace HeadsetMouseBattery;

// Transport adapted from deddroid/logitech-g435-battery (MIT).
// See THIRD-PARTY-NOTICES.txt.
internal static class G435AcbBatteryReader
{
    private const byte ReportId = 6;
    private const int OutputLength = 515;
    private const int FeatureLength = 64;

    public static bool IsConnected() => DeviceList.Local.GetHidDevices(0x046D, 0x0ACB).Any();

    public static int ReadMillivolts()
    {
        var devices = DeviceList.Local.GetHidDevices(0x046D, 0x0ACB).ToArray();
        Log($"candidates={devices.Length}");
        if (devices.Length == 0)
            throw new IOException("USB-приёмник G435 046D:0ACB не найден.");

        var device = devices.FirstOrDefault(d => d.GetMaxOutputReportLength() == OutputLength &&
            d.GetMaxFeatureReportLength() == FeatureLength && d.GetMaxInputReportLength() >= 2);
        if (device is null || !device.TryOpen(out var stream))
            throw new IOException("Не удалось открыть интерфейс чтения приёмника G435.");

        using (stream)
        {
            stream.ReadTimeout = 100;
            stream.WriteTimeout = 500;
            try
            {
                if (Bridge(stream, 0x01, []) is not (0x5A or 0xFE))
                    throw new IOException("Приёмник отклонил начало проверки.");

                for (var i = 0; i < 16; i++)
                    if (ReadFeature(stream)[1] == 0xFF) break;

                // Check the connection before GET_BATTERY.
                var status = Query(stream, 0x0E, 1, 1, [0xE3], (reply, _) => ParseConnection(reply));
                if (status == 0) throw new IOException("Наушники не подключены к приёмнику.");
                if (status is null) throw new IOException("Приёмник не ответил на проверку соединения.");

                var millivolts = Query(stream, 0x06, 2, 1, [0x00, 0x31], ParseBattery);
                if (millivolts is >= 2500 and <= 4600) return millivolts.Value;

                // Mode 1 routes the battery request to the headset.
                Query(stream, 0x0E, 3, 2, [0xE1, 0x01], (_, _) => 0);
                millivolts = Query(stream, 0x06, 4, 1, [0x00, 0x31], ParseBattery);
                if (millivolts is >= 2500 and <= 4600) return millivolts.Value;
                throw new IOException("Приёмник не вернул напряжение батареи.");
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                Log($"read_failed {ex.GetType().Name}: {ex.Message}");
                throw;
            }
            finally
            {
                // A missing enter ACK does not prove that the enter command failed.
                try
                {
                    if (Bridge(stream, 0x08, []) != 0x5A)
                        throw new IOException("Неожиданный ответ на завершение сеанса.");
                }
                catch (Exception ex) when (ex is IOException or TimeoutException)
                {
                    Log($"exit_failed {ex.GetType().Name}: {ex.Message}");
                    throw new IOException("Приёмник не подтвердил завершение проверки. Если звук не вернулся, переподключите USB-приёмник.", ex);
                }
            }
        }
    }

    private static byte Bridge(HidStream stream, byte command, byte[] payload)
    {
        var report = new byte[OutputLength];
        report[0] = ReportId;
        report[1] = command;
        report[2] = 0x03;
        payload.CopyTo(report, 3);
        Log($"tx={Convert.ToHexString(report.AsSpan(0, 3 + payload.Length))}");
        stream.Write(report);

        var reply = new byte[stream.Device.GetMaxInputReportLength()];
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 800)
        {
            try
            {
                if (stream.Read(reply) >= 2 && reply[0] == ReportId)
                {
                    Log($"ack={reply[1]:X2}");
                    return reply[1];
                }
            }
            catch (TimeoutException) { }
        }
        throw new TimeoutException("Приёмник не подтвердил команду.");
    }

    private static byte[] ReadFeature(HidStream stream)
    {
        var reply = new byte[FeatureLength];
        reply[0] = ReportId;
        stream.GetFeature(reply);
        return reply;
    }

    private static int? Query(HidStream stream, byte category, byte sequence, byte length, byte[] payload,
        Func<byte[], byte, int?> parse)
    {
        var command = new byte[7 + payload.Length];
        command[0] = (byte)(5 + payload.Length); // Little-endian command size.
        command[2] = 0x50;
        command[3] = 0x41;
        command[4] = category;
        command[5] = sequence;
        command[6] = length;
        payload.CopyTo(command, 7);
        if (Bridge(stream, 0x04, command) != 0x5A)
            throw new IOException("Приёмник не принял команду чтения.");

        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 800)
        {
            var reply = ReadFeature(stream);
            if (reply[1] != 0xFF)
            {
                Log($"rx={Convert.ToHexString(reply)}");
                var value = parse(reply, sequence);
                if (value.HasValue) return value;
            }
            Thread.Sleep(30);
        }
        return null;
    }

    private static int? ParseBattery(byte[] reply, byte sequence)
    {
        for (var i = 0; i + 6 < reply.Length; i++)
            if (reply[i] == 0x07 && reply[i + 1] == 0x00 && reply[i + 2] == 0x06 &&
                reply[i + 3] == (sequence | 0x80) && reply[i + 4] == 0x00)
                return reply[i + 5] | (reply[i + 6] << 8);
        return null;
    }

    private static int? ParseConnection(byte[] reply)
    {
        for (var i = 0; i + 3 < reply.Length; i++)
            if (reply[i] == 0x02 && reply[i + 1] == 0 && reply[i + 2] == 0xE3)
                return reply[i + 3];
        return null;
    }

    private static void Log(string message) => TelemetryLog.Write("G435", $"0acb {message}");
}
