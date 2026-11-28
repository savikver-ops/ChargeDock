using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Windows.Devices.Enumeration;
using Windows.Devices.Power;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace HeadsetMouseBattery;

public partial class MainWindow : Window
{
    private readonly Forms.NotifyIcon tray;
    private readonly Forms.NotifyIcon mouseTray;
    private readonly Forms.NotifyIcon headphonesTray;
    private Forms.ToolStripMenuItem? headphonesTrayToggle;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ObservableCollection<DeviceBattery> batteries = new();
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private DeviceBattery? lastHeadphones;
    private DeviceBattery? lastMouse;
    private bool headphonesCharging;
    private readonly List<ChargeSample> headphonesHistory = new();
    private readonly List<ChargeSample> mouseHistory = new();
    private UIElement? mainView;
    private readonly string historyFile = Path.Combine(AppContext.BaseDirectory, "data", "charge-history.csv");
    private readonly string headphoneResetMarker = Path.Combine(AppContext.BaseDirectory, "data", "g435-history-reset-v1.done");
    private DateTime lastHistorySave = DateTime.MinValue;
    private readonly Popup trayCard = new() { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Absolute, Width = 160, Height = 160 };
    private readonly DispatcherTimer trayCardTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Drawing.Point trayAnchor;
    private Drawing.Point? mouseIconPoint;
    private Drawing.Point? headphonesIconPoint;
    private readonly string trayPositionFile = Path.Combine(AppContext.BaseDirectory, "data", "tray-position-v2.txt");
    private string? trayCardDevice;
    private readonly bool startHidden;
    public MainWindow(bool startHidden = false)
    {
        this.startHidden = startHidden;
        InitializeComponent();
        mainView = Content as UIElement;
        LoadTrayPoints();
        Closing += (_, e) => { if (!System.Windows.Application.Current.Dispatcher.HasShutdownStarted) { e.Cancel = true; Hide(); } };
        LoadHistory();
        ResetHeadphonesHistoryOnce();
        tray = new Forms.NotifyIcon { Icon = Drawing.SystemIcons.Information, Visible = false, Text = " " };
        mouseTray = new Forms.NotifyIcon { Visible = true, Text = string.Empty };
        headphonesTray = new Forms.NotifyIcon { Visible = true, Text = string.Empty };
        mouseTray.MouseMove += (_, _) => { if (mouseIconPoint is null) { mouseIconPoint = Forms.Cursor.Position; headphonesIconPoint ??= new Drawing.Point(mouseIconPoint.Value.X - 32, mouseIconPoint.Value.Y); SaveTrayPoints(); } ShowTrayCard(lastMouse, mouseHistory, "Мышь"); };
        headphonesTray.MouseMove += (_, _) => { if (headphonesIconPoint is null) { headphonesIconPoint = Forms.Cursor.Position; mouseIconPoint ??= new Drawing.Point(headphonesIconPoint.Value.X + 32, headphonesIconPoint.Value.Y); SaveTrayPoints(); } ShowTrayCard(lastHeadphones, headphonesHistory, "Наушники"); };
        trayCardTimer.Tick += (_, _) => { var p = Forms.Cursor.Position; if (Math.Abs(p.X - trayAnchor.X) > 36 || Math.Abs(p.Y - trayAnchor.Y) > 36) { trayCard.IsOpen = false; trayCardTimer.Stop(); } };
        tray.DoubleClick += (_, _) => TogglePopup();
        var menu = new Forms.ContextMenuStrip();
        headphonesTrayToggle = new Forms.ToolStripMenuItem("Показывать G435 в трее") { Checked = true, CheckOnClick = true };
        headphonesTrayToggle.CheckedChanged += (_, _) => headphonesTray.Visible = headphonesTrayToggle.Checked;
        menu.Items.Add(headphonesTrayToggle);
        menu.Items.Add("Обновить", null, async (_, _) => await RefreshAsync());
        menu.Items.Add("Выход", null, (_, _) => System.Windows.Application.Current.Shutdown());
        tray.ContextMenuStrip = menu; mouseTray.ContextMenuStrip = menu; headphonesTray.ContextMenuStrip = menu; mouseTray.ContextMenuStrip = menu; headphonesTray.ContextMenuStrip = menu;
        EnsureStartupEntry();
        timer.Tick += async (_, _) => await RefreshAsync();
        timer.Start();
        Loaded += async (_, _) => await RefreshAsync();
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try { var dark = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int)); } catch { }
    }
    private async Task RefreshAsync()
    {
        if (!await refreshLock.WaitAsync(0)) return;
        try
        {
            var selector = Battery.GetDeviceSelector();
            var devices = await DeviceInformation.FindAllAsync(selector);
            batteries.Clear();
            foreach (var device in devices)
            {
                try
                {
                    var battery = await Battery.FromIdAsync(device.Id);
                    var report = battery.GetReport();
                    if (report.RemainingCapacityInMilliwattHours is not null && report.FullChargeCapacityInMilliwattHours is not null && report.FullChargeCapacityInMilliwattHours > 0)
                        batteries.Add(new(device.Name, (int)(100 * report.RemainingCapacityInMilliwattHours.Value / report.FullChargeCapacityInMilliwattHours.Value)));
                }
                catch { }
            }
            var logitechTask = Task.Run(() => LogitechBatteryReader.Read().ToList());
            var g435Task = Task.Run(() => G435BatteryReader.Read().ToList());
            await Task.WhenAll(logitechTask, g435Task);
            var logitechDevices = logitechTask.Result;
            foreach (var logitech in logitechDevices)
                batteries.Add(new(logitech.Name, logitech.Percent, logitech.Charging));
            foreach (var g435 in g435Task.Result)
                batteries.Add(new(g435.Name, g435.Percent, g435.Charging));
            // Keep the two supported devices strictly separated. Generic
            // Windows battery names can otherwise make one result appear in
            // the other card when both HID readers answer close together.
            var headphones = batteries.FirstOrDefault(x => x.Name.Equals("Logitech G435", StringComparison.OrdinalIgnoreCase));
            var mouse = batteries.FirstOrDefault(x => x.Name.Equals("Logitech G PRO X SUPERLIGHT", StringComparison.OrdinalIgnoreCase));
            if (headphones is not null)
            {
                if (lastHeadphones is not null && headphones.Percent >= 98 && lastHeadphones.Percent <= 95) headphonesCharging = true;
                else if (headphones.Percent < 98) headphonesCharging = false;
                if (!headphonesCharging) lastHeadphones = new DeviceBattery(headphones.Name, SmoothPercent(headphonesHistory, headphones.Percent), headphones.Charging);
            }
            if (mouse is not null) lastMouse = new DeviceBattery(mouse.Name, SmoothPercent(mouseHistory, mouse.Percent), mouse.Charging);
            var now = DateTime.Now;
            if (headphones is not null && !headphonesCharging && !headphones.Charging) AddSample(headphonesHistory, now, headphones.Percent);
            if (mouse is not null && !mouse.Charging) AddSample(mouseHistory, now, mouse.Percent);
            if ((now - lastHistorySave).TotalMinutes >= 1) SaveHistory(now);
            headphones = lastHeadphones;
            mouse = lastMouse;
            HeadphonesName.Text = "Logitech G435";
            MouseName.Text = "Logitech G PRO X SUPERLIGHT";
            HeadphonesLevel.Text = headphones is null ? "—" : $"{headphones.Percent}%";
            MouseLevel.Text = mouse is null ? "—" : $"{mouse.Percent}%";
            if (headphonesCharging)
            {
                HeadphonesLevel.Text = "На зарядке";
            }
            HeadphonesState.Fill = headphones is null ? System.Windows.Media.Brushes.IndianRed : System.Windows.Media.Brushes.MediumSeaGreen;
            MouseState.Fill = mouse is null ? System.Windows.Media.Brushes.IndianRed : System.Windows.Media.Brushes.MediumSeaGreen;
            tray.Text = $"Наушники: {headphones?.Percent.ToString() ?? "—"}% | Мышь: {mouse?.Percent.ToString() ?? "—"}%";
            UpdateTray(mouseTray, "M", mouse, "Мышь");
            UpdateTray(headphonesTray, "H", headphones, "Наушники");
        }
        catch { }
        finally { refreshLock.Release(); }
    }
    private static bool IsHeadphone(string name) => new[] { "head", "buds", "airpod", "sony", "jabra", "науш", "гарнит" }.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
    private static bool IsMouse(string name) => new[] { "mouse", "мыш", "logitech", "razer", "mx master" }.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
    private static void AddSample(List<ChargeSample> history, DateTime time, int percent) { history.Add(new(time, percent)); }
    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(historyFile)) return;
            foreach (var line in File.ReadLines(historyFile).Skip(1))
            {
                var parts = line.Split(';');
                if (parts.Length != 3 || !DateTime.TryParse(parts[0], out var time) || !int.TryParse(parts[2], out var percent)) continue;
                (parts[1].Equals("G435", StringComparison.OrdinalIgnoreCase) ? headphonesHistory : mouseHistory).Add(new(time, Math.Clamp(percent, 0, 100)));
            }
        }
        catch { }
    }
    private void ResetHeadphonesHistoryOnce()
    {
        try
        {
            if (File.Exists(headphoneResetMarker) || !File.Exists(historyFile)) return;
            var lines = File.ReadLines(historyFile).Where(line => !line.Contains(";G435;", StringComparison.OrdinalIgnoreCase)).ToList();
            File.WriteAllLines(historyFile, lines);
            headphonesHistory.Clear();
            File.WriteAllText(headphoneResetMarker, DateTime.Now.ToString("O"));
        }
        catch { }
    }
    private void SaveHistory(DateTime now)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(historyFile)!);
            using var writer = new StreamWriter(historyFile, false);
            writer.WriteLine("time;device;percent");
            foreach (var sample in headphonesHistory) writer.WriteLine($"{sample.Time:O};G435;{sample.Percent}");
            foreach (var sample in mouseHistory) writer.WriteLine($"{sample.Time:O};Mouse;{sample.Percent}");
            lastHistorySave = now;
        }
        catch { }
    }
    private static int SmoothPercent(List<ChargeSample> history, int current) { var recent = history.TakeLast(10).Select(x => x.Percent).Append(current).ToArray(); return (int)Math.Round(recent.Average()); }
    private static string FormatEstimate(List<ChargeSample> history, DeviceBattery? battery)
    {
        if (battery is null || history.Count < 2) return "Remaining: collecting data";

        // Use the full history, but sum only active intervals. A long gap means
        // the computer was asleep/off and must not count as device usage. A
        // large upward jump is a charging event and starts a new cycle.
        var samples = history.OrderBy(x => x.Time).ToList();
        double activeHours = 0;
        double discharge = 0;
        for (var i = 1; i < samples.Count; i++)
        {
            var older = samples[i - 1];
            var newer = samples[i];
            var gap = newer.Time - older.Time;
            if (gap > TimeSpan.FromMinutes(10) || newer.Percent - older.Percent >= 4) continue;
            activeHours += gap.TotalHours;
            if (older.Percent > newer.Percent)
            {
                discharge += older.Percent - newer.Percent;
            }
        }

        if (activeHours < 0.25 || discharge <= 0) return $"Remaining: estimate pending ({battery.Percent}%)";
        var perHour = discharge / activeHours;
        return $"Remaining: ~{battery.Percent / perHour:0.0} h (use {perHour:0.0}%/h)";
    }
    private void TogglePopup() { if (IsVisible) Hide(); else { Show(); Activate(); } }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (mainView is null) return;
        var panel = new StackPanel { Margin = new Thickness(26, 20, 26, 16) };
        var title = new Grid { Margin = new Thickness(0, 0, 0, 18) }; title.ColumnDefinitions.Add(new ColumnDefinition()); title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.Children.Add(new TextBlock { Text = "Настройки", FontSize = 23, FontWeight = FontWeights.SemiBold });
        var back = new System.Windows.Controls.Button { Content = "← К устройствам", Width = 146, Height = 38, Style = (Style)FindResource("RoundButton") }; Grid.SetColumn(back, 1); title.Children.Add(back); panel.Children.Add(title);
        panel.Children.Add(new TextBlock { Text = "СИСТЕМНЫЙ ТРЕЙ", FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), Margin = new Thickness(0, 0, 0, 7) });
        var startupCheck = new System.Windows.Controls.CheckBox { IsChecked = IsStartupEnabled(), HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Style = (Style)FindResource("SwitchCheckBox") };
        var headphonesCheck = new System.Windows.Controls.CheckBox { IsChecked = headphonesTray.Visible, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Style = (Style)FindResource("SwitchCheckBox") };
        var mouseCheck = new System.Windows.Controls.CheckBox { IsChecked = mouseTray.Visible, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Style = (Style)FindResource("SwitchCheckBox") };
        AddSettingsRow(panel, "Запускать ChargeDock с Windows", startupCheck); AddSettingsRow(panel, "Показывать наушники", headphonesCheck); AddSettingsRow(panel, "Показывать мышь", mouseCheck);
        startupCheck.Checked += (_, _) => SetStartupEnabled(true); startupCheck.Unchecked += (_, _) => SetStartupEnabled(false);
        headphonesCheck.Checked += (_, _) => headphonesTray.Visible = true; headphonesCheck.Unchecked += (_, _) => headphonesTray.Visible = false;
        mouseCheck.Checked += (_, _) => mouseTray.Visible = true; mouseCheck.Unchecked += (_, _) => mouseTray.Visible = false;
        timer.Interval = TimeSpan.FromSeconds(1);
        var settingsGrid = new Grid { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(21, 30, 43)), Margin = new Thickness(12) };
        settingsGrid.Children.Add(new Border { BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(53, 66, 86)), BorderThickness = new Thickness(1) });
        settingsGrid.Children.Add(panel); Content = settingsGrid;
        back.Click += (_, _) => Content = mainView;
    }
    private static void AddSettingsRow(System.Windows.Controls.Panel panel, string label, UIElement control)
    {
        var row = new Grid { MinHeight = 56 }; row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }); Grid.SetColumn(control, 1); row.Children.Add(control); panel.Children.Add(row);
        panel.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(53, 66, 86)) });
    }
    private static bool IsStartupEnabled()
    {
        try { using var key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run"); return key?.GetValue("ChargeDock") is not null; } catch { return false; }
    }
    private static void EnsureStartupEntry()
    {
        if (IsStartupEnabled()) SetStartupEnabled(true);
    }
    private static void SetStartupEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run");
            if (enabled) key?.SetValue("ChargeDock", $"\"{Environment.ProcessPath}\" --tray"); else key?.DeleteValue("ChargeDock", false);
        }
        catch { }
    }
    private void ShowTrayCard(DeviceBattery? battery, List<ChargeSample> history, string name)
    {
        if (battery is null) return;
        if (trayCard.IsOpen && trayCardDevice == name) return;
        var stack = new System.Windows.Controls.StackPanel { Width = 134, VerticalAlignment = VerticalAlignment.Top };
        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = name, Foreground = System.Windows.Media.Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = battery.Charging ? "Заряжается" : $"{battery.Percent}%", Foreground = System.Windows.Media.Brushes.White, FontSize = 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 8) });
        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = battery.Charging ? "Процент во время зарядки недоступен" : FormatEstimate(history, battery), Foreground = System.Windows.Media.Brushes.LightGray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        trayCard.Child = new System.Windows.Controls.Border { Width = 160, Height = 160, Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 30, 44)), BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 90, 120)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = stack };
        var cursor = Forms.Cursor.Position; trayAnchor = cursor; trayCardDevice = name;
        trayCard.HorizontalOffset = SystemParameters.WorkArea.Right - 285;
        trayCard.VerticalOffset = SystemParameters.WorkArea.Bottom - 165;
        trayCard.IsOpen = true; trayCardTimer.Start();
    }
    private void LoadTrayPoints()
    {
        try { if (!File.Exists(trayPositionFile)) return; var p = File.ReadAllText(trayPositionFile).Split(';'); if (p.Length == 4 && int.TryParse(p[0], out var mx) && int.TryParse(p[1], out var my) && int.TryParse(p[2], out var hx) && int.TryParse(p[3], out var hy)) { mouseIconPoint = new Drawing.Point(mx, my); headphonesIconPoint = new Drawing.Point(hx, hy); } } catch { }
    }
    private void SaveTrayPoints()
    {
        try { if (mouseIconPoint is not Drawing.Point m || headphonesIconPoint is not Drawing.Point h) return; Directory.CreateDirectory(Path.GetDirectoryName(trayPositionFile)!); File.WriteAllText(trayPositionFile, $"{m.X};{m.Y};{h.X};{h.Y}"); } catch { }
    }
    private static void UpdateTray(Forms.NotifyIcon icon, string letter, DeviceBattery? battery, string deviceName)
    {
        var percent = battery?.Percent;
        icon.Text = string.Empty;
        icon.Icon?.Dispose();
        using var bitmap = new Drawing.Bitmap(32, 32);
        using var graphics = Drawing.Graphics.FromImage(bitmap);
        graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(Drawing.Color.Transparent);
        var customPath = Path.Combine(AppContext.BaseDirectory, "assets", letter == "M" ? "mouse-tray.png" : "headphones-tray.png");
        var customIcon = File.Exists(customPath) ? Drawing.Image.FromFile(customPath) : null;
        if (customIcon is not null) { using (customIcon) graphics.DrawImage(customIcon, 4, 4, 24, 24); }
        using var background = new Drawing.SolidBrush(Drawing.Color.FromArgb(235, 25, 34, 48));
        graphics.FillEllipse(background, 1, 1, 30, 30);
        using var pen = new Drawing.Pen(Drawing.Color.FromArgb(235, 224, 232, 242), 2.1f) { StartCap = Drawing.Drawing2D.LineCap.Round, EndCap = Drawing.Drawing2D.LineCap.Round };
        if (letter == "M") { graphics.DrawArc(pen, 9, 5, 14, 22, 180, 180); graphics.DrawArc(pen, 9, 5, 14, 22, 0, 180); graphics.DrawLine(pen, 16, 6, 16, 14); }
        else { graphics.DrawArc(pen, 7, 5, 18, 19, 180, 180); graphics.DrawLine(pen, 7, 15, 7, 23); graphics.DrawLine(pen, 25, 15, 25, 23); graphics.DrawArc(pen, 4, 18, 7, 7, 90, 180); graphics.DrawArc(pen, 21, 18, 7, 7, 270, 180); }
        if (File.Exists(customPath)) using (var replacement = Drawing.Image.FromFile(customPath)) graphics.DrawImage(replacement, 4, 4, 24, 24);
        using var temporaryIcon = Drawing.Icon.FromHandle(bitmap.GetHicon());
        icon.Icon = (Drawing.Icon)temporaryIcon.Clone();
    }
    protected override void OnClosed(EventArgs e) { tray.Visible = false; mouseTray.Visible = false; headphonesTray.Visible = false; tray.Dispose(); mouseTray.Dispose(); headphonesTray.Dispose(); base.OnClosed(e); }
    private record DeviceBattery(string Name, int Percent, bool Charging = false);
    private record ChargeSample(DateTime Time, int Percent);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

