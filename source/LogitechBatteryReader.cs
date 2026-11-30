using HidSharp;
using System.IO;

namespace HeadsetMouseBattery;

internal static class LogitechBatteryReader
{
    private const byte SwId = 0x0A;
    public static IEnumerable<(string Name, int Percent, bool Charging)> Read()
    {
        var devices = new HidDeviceLoader().GetDevices(0x046D, 0xC547).Concat(new HidDeviceLoader().GetDevices(0x046D, 0xC094)).OfType<HidDevice>().ToList();
        foreach (var device in devices.Where(d => d.GetMaxOutputReportLength() == 7 && d.GetMaxInputReportLength() == 7))
        {
            Log($"HID {device.DevicePath} input={device.GetMaxInputReportLength()} output={device.GetMaxOutputReportLength()}");
            if (device.GetMaxInputReportLength() < 7 || device.GetMaxOutputReportLength() < 7) continue;
            var pidPart = device.DevicePath.Contains("pid_c094", StringComparison.OrdinalIgnoreCase) ? "pid_c094" : "pid_c547";
            var longDevice = devices.FirstOrDefault(d => d.DevicePath.Contains(pidPart, StringComparison.OrdinalIgnoreCase) && d.GetMaxOutputReportLength() == 20 && d.GetMaxInputReportLength() == 20);
            if (!device.TryOpen(out HidStream? stream) || longDevice is null || !longDevice.TryOpen(out HidStream? longStream)) continue;
            using (stream)
            using (longStream)
            {
                stream.ReadTimeout = 300;
                longStream.ReadTimeout = 300;
                Send(stream, longStream, 0xFF, 0x81, 0x02, 0x00, 0x00, 0x00);
                Send(stream, longStream, 0xFF, 0x80, 0x02, 0x02, 0x00, 0x00);
                foreach (byte slot in new byte[] { 1, 2, 3, 4, 5, 6, 0xFF })
                {
                    var features = EnumerateFeatures(stream, longStream, slot);
                    Log($"slot {slot}: {string.Join(',', features.Keys.Select(x => x.ToString("X4")))}");
                    if (features.TryGetValue(0x1000, out var levelFeature))
                    {
                        var response = Send(stream, longStream, slot, levelFeature, SwId, 0x00, 0x00, 0x00);
                        var level = response is { Length: >= 7 } ? response[4] : 0;
                        Log($"slot {slot} battery1000 reply={Hex(response)} level={level}");
                        if (level > 0 && level <= 100) yield return ("Logitech G PRO X SUPERLIGHT", level, device.DevicePath.Contains("pid_c094", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (features.TryGetValue(0x1004, out var unifiedFeature))
                    {
                        var response = Send(stream, longStream, slot, unifiedFeature, (byte)(0x10 | SwId), 0x00, 0x00, 0x00);
                        var level = response is { Length: >= 7 } ? response[4] : 0;
                        Log($"slot {slot} battery1004 reply={Hex(response)} level={level}");
                        if (level > 0 && level <= 100) yield return ("Logitech G PRO X SUPERLIGHT", level, device.DevicePath.Contains("pid_c094", StringComparison.OrdinalIgnoreCase));
                    }
                }
            }
        }
    }
    private static Dictionary<ushort, byte> EnumerateFeatures(HidStream stream, HidStream longStream, byte slot)
    {
        var result = new Dictionary<ushort, byte>();
        var root = Send(stream, longStream, slot, 0x00, SwId, 0x00, 0x01, 0x00);
        if (root is not { Length: >= 5 } || root[2] == 0x8F || root[2] == 0xFF || root[4] == 0) { Log($"slot {slot} root={Hex(root)}"); return result; }
        var featureSet = root[4]; result[0x0001] = featureSet;
        var countReply = Send(stream, longStream, slot, featureSet, SwId, 0x00, 0x00, 0x00);
        if (countReply is not { Length: >= 5 } || countReply[2] == 0x8F || countReply[2] == 0xFF) { Log($"slot {slot} count={Hex(countReply)}"); return result; }
        for (byte i = 0; i <= countReply[4]; i++)
        {
            var featureReply = Send(stream, longStream, slot, featureSet, (byte)(0x10 | SwId), i, 0x00, 0x00);
            if (featureReply is { Length: >= 6 }) result[(ushort)((featureReply[4] << 8) | featureReply[5])] = i;
        }
        return result;
    }
    private static byte[]? Send(HidStream writeStream, HidStream readStream, byte device, byte feature, byte function, params byte[] parameters)
    {
        var request = new byte[Math.Max(7, writeStream.Device.GetMaxOutputReportLength())];
        request[0] = 0x10; request[1] = device; request[2] = feature; request[3] = function;
        Array.Copy(parameters, 0, request, 4, Math.Min(parameters.Length, request.Length - 4));
        try
        {
            Log($"tx={Hex(request)}");
            writeStream.Write(request);
            var reply = new byte[Math.Max(20, readStream.Device.GetMaxInputReportLength())];
            var count = readStream.Read(reply);
            var result = reply.Take(count).ToArray();
            Log($"rx={Hex(result)}");
            return result;
        }
        catch (Exception ex) { Log($"send failed: {ex.GetType().Name}: {ex.Message}"); return null; }
    }
    private static void Log(string text) => TelemetryLog.Write("Mouse", text);
    private static string Hex(byte[]? data) => data is null ? "null" : Convert.ToHexString(data);
}
