using HidSharp;
using System.IO;

namespace HeadsetMouseBattery;

internal static class G435BatteryReader
{
    public static IEnumerable<(string Name, int Percent, bool Charging)> Read()
    {
        var devices = new HidDeviceLoader().GetDevices(0x046D, 0x0ADF).OfType<HidDevice>().ToList();
        Log($"candidates={devices.Count}");
        foreach (var device in devices)
        {
            Log($"candidate {device.DevicePath} input={device.GetMaxInputReportLength()} output={device.GetMaxOutputReportLength()}");
            if (device.GetMaxInputReportLength() < 64 || device.GetMaxOutputReportLength() < 64 || !device.TryOpen(out HidStream? readStream) || !device.TryOpen(out HidStream? writeStream)) continue;
            using (readStream)
            using (writeStream)
            {
                readStream.ReadTimeout = 100; writeStream.WriteTimeout = 500; int? millivolts = null;
                var inbox = new List<byte[]>(); using var stop = new CancellationTokenSource();
                var reader = Task.Run(() => { var buffer = new byte[65]; while (!stop.IsCancellationRequested) { try { var count = readStream.Read(buffer); if (count > 0) lock (inbox) inbox.Add(buffer.Take(count).ToArray()); } catch { } } });
                try
                {
                    Send(writeStream, Frame(0x84, new byte[] { 0x01 }));
                    Send(writeStream, Frame(0x85, new byte[] { 0x01 }));
                    try
                    {
                        Send(writeStream, Frame(0x80, Hex("504106010d002534125a5a01000000f0000000")));
                        Send(writeStream, PaFrame(0x0E, 0x01, new byte[] { 0xE0 })); Send(writeStream, PaFrame(0x0E, 0x02, new byte[] { 0xE1, 0x01 })); Send(writeStream, PaFrame(0x0E, 0x01, new byte[] { 0xE0 }));
                        Send(writeStream, PaFrame(0x06, 0x01, new byte[] { 0x00, 0x31 })); Thread.Sleep(300);
                        lock (inbox) foreach (var reply in inbox) { Log($"reply={Hex(reply)}"); if (TryReadMillivolts(reply, out var value)) millivolts = value; }
                    }
                    finally { Send(writeStream, Frame(0x85, new byte[] { 0x02 })); }
                }
                catch (Exception ex) { Log($"read failed: {ex.GetType().Name}: {ex.Message}"); }
                stop.Cancel(); try { reader.Wait(500); } catch { }
                if (millivolts is int mv) { var percent = VoltageToPercent(mv); Log($"battery={mv}mV => {percent}%"); yield return ("Logitech G435", percent, false); }
            }
        }
    }
    private static void Send(HidStream stream, byte[] frame) { var output = new byte[65]; Buffer.BlockCopy(frame, 0, output, 1, 64); Log($"tx={Hex(frame)}"); stream.Write(output); }
    private static byte[] PaFrame(byte category, byte length, byte[] payload) { var body = new byte[5 + payload.Length]; body[0] = 0x50; body[1] = 0x41; body[2] = category; body[3] = 0x02; body[4] = length; Buffer.BlockCopy(payload, 0, body, 5, payload.Length); return Frame(0x80, body); }
    private static byte[] Frame(byte command, byte[] body) { var frame = new byte[64]; frame[0] = command; frame[1] = (byte)body.Length; Buffer.BlockCopy(body, 0, frame, 4, body.Length); var crc = Crc16(frame); frame[2] = (byte)crc; frame[3] = (byte)(crc >> 8); return frame; }
    private static ushort Crc16(byte[] data) { ushort crc = 0; foreach (var value in data) { crc ^= (ushort)(value << 8); for (var i = 0; i < 8; i++) crc = (ushort)(((crc & 0x8000) != 0) ? ((crc << 1) ^ 0x1021) : (crc << 1)); } return crc; }
    private static bool TryReadMillivolts(byte[] data, out int millivolts) { millivolts = 0; for (var i = 0; i + 6 < data.Length; i++) if (data[i] == 0x07 && data[i + 1] == 0x00 && data[i + 2] == 0x06 && (data[i + 3] & 0x80) != 0 && data[i + 4] == 0x00) { var value = data[i + 5] | (data[i + 6] << 8); if (value is >= 2500 and <= 4600) { millivolts = value; return true; } } return false; }
    internal static int VoltageToPercent(int mv) { int[] volts = { 4200, 4150, 4100, 4050, 4000, 3950, 3900, 3850, 3800, 3750, 3700, 3650, 3600, 3550, 3500, 3400 }; int[] pcts = { 100, 95, 90, 85, 80, 75, 70, 62, 55, 45, 35, 25, 15, 10, 5, 0 }; if (mv >= volts[0]) return 100; if (mv <= volts[^1]) return 0; for (var i = 0; i < volts.Length - 1; i++) if (mv <= volts[i] && mv >= volts[i + 1]) return (int)Math.Round(pcts[i + 1] + (mv - volts[i + 1]) * (pcts[i] - pcts[i + 1]) / (double)(volts[i] - volts[i + 1])); return 0; }
    private static void Log(string text) => TelemetryLog.Write("G435", text);
    private static string Hex(byte[] data) => Convert.ToHexString(data);
    private static byte[] Hex(string value) { var result = new byte[value.Length / 2]; for (var i = 0; i < result.Length; i++) result[i] = Convert.ToByte(value.Substring(i * 2, 2), 16); return result; }
}
