using System.Windows;

namespace HeadsetMouseBattery;

public partial class App : System.Windows.Application
{
    private static Mutex? instanceMutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        instanceMutex = new Mutex(true, "ChargeDock.SingleInstance.1.0.45", out var isFirstInstance);
        if (!isFirstInstance) { Shutdown(); return; }
        base.OnStartup(e);
        var startHidden = e.Args.Any(arg => arg.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow(startHidden);
        window.Show();
        if (startHidden) window.Hide();
    }
}

