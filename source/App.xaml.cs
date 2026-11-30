using System.Windows;
using System.Diagnostics;

namespace HeadsetMouseBattery;

public partial class App : System.Windows.Application
{
    private static Mutex? instanceMutex;
    private static EventWaitHandle? showWindowEvent;
    protected override void OnStartup(StartupEventArgs e)
    {
        var startHidden = e.Args.Any(arg => arg.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ChargeDock.ShowWindow");
        var restart = e.Args.Any(arg => arg.Equals("--restart", StringComparison.OrdinalIgnoreCase));
        instanceMutex = new Mutex(false, "ChargeDock.SingleInstance.1.0.45");
        bool isFirstInstance;
        try { isFirstInstance = instanceMutex.WaitOne(restart ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { isFirstInstance = true; }
        if (!isFirstInstance)
        {
            if (!startHidden) showWindowEvent.Set();
            Shutdown();
            return;
        }
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow(startHidden);
        window.Show();
        if (startHidden) window.Hide();
        _ = Task.Run(() =>
        {
            while (true)
            {
                showWindowEvent.WaitOne();
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    window.Show();
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                    window.Activate();
                }));
            }
        });
    }
    public static void RestartInTray()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--tray --restart")
            {
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = true
            });
            Current.Shutdown();
        }
        catch (Exception ex)
        {
            TelemetryLog.Write("App", $"restart_failed {ex.GetType().Name}: {ex.Message}");
            System.Windows.MessageBox.Show("Не удалось перезапустить ChargeDock: " + ex.Message);
        }
    }
}
