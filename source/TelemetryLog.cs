using System.IO;
using System.Text;

namespace HeadsetMouseBattery;

internal static class TelemetryLog
{
    private static readonly object Gate = new();
    internal static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "data", "telemetry");

    public static void Write(string device, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = Path.Combine(Folder, device + ".log");
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch { }
    }
}
