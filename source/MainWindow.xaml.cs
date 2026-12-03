using System.Collections.ObjectModel;
using System.IO;
using System.Text;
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
    private DeviceBattery? manualHeadphones;
    private DateTime? manualHeadphonesAt;
    private bool checkingManualHeadphones;
    private bool acbReceiverDetected;
    private DeviceBattery? lastMouse;
    private bool headphonesCharging;
    private DateTime? lastFreshHeadphonesAt;
    private DateTime? lastFreshMouseAt;
    private readonly Queue<ChargeSample> recentHeadphoneReadings = new();
    private int chargingPeakPercent;
    private int chargingDropReadings;
    private readonly List<ChargeSample> headphonesHistory = new();
    private readonly List<ChargeSample> mouseHistory = new();
    private UIElement? mainView;
    private readonly string historyFile = Path.Combine(AppContext.BaseDirectory, "data", "charge-history.csv");
    private DateTime lastHistorySave = DateTime.MinValue;
    private readonly Popup trayCard = new() { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Absolute, Width = 160, Height = 160 };
    private readonly DispatcherTimer trayCardTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Drawing.Point trayAnchor;
    private Drawing.Point? mouseIconPoint;
    private Drawing.Point? headphonesIconPoint;
    private readonly string trayPositionFile = Path.Combine(AppContext.BaseDirectory, "data", "tray-position-v2.txt");
    private readonly string scaleStyleFile = Path.Combine(AppContext.BaseDirectory, "data", "tray-scale-style.txt");
    private TrayScaleStyle selectedScaleStyle = TrayScaleStyle.Ruler;
    private enum TrayScaleStyle { Ruler, Segments, Dots, Focus }
    private string? trayCardDevice;
    private readonly bool startHidden;
    public MainWindow(bool startHidden = false)
    {
        this.startHidden = startHidden;
        InitializeComponent();
        mainView = Content as UIElement;
        LoadTrayPoints();
        LoadScaleStyle();
        Closing += (_, e) => { if (!System.Windows.Application.Current.Dispatcher.HasShutdownStarted) { e.Cancel = true; Hide(); } };
        LoadHistory();
        foreach (var sample in headphonesHistory.TakeLast(30).Where(s => (DateTime.Now - s.Time).TotalSeconds <= 90))
            recentHeadphoneReadings.Enqueue(sample);
        tray = new Forms.NotifyIcon { Icon = Drawing.SystemIcons.Information, Visible = false, Text = " " };
        mouseTray = new Forms.NotifyIcon { Visible = false, Text = string.Empty };
        headphonesTray = new Forms.NotifyIcon { Visible = false, Text = string.Empty };
        try { SetTrayIcon(mouseTray, "M"); }
        catch (Exception ex) { TelemetryLog.Write("App", $"mouse_icon_failed {ex.GetType().Name}: {ex.Message}"); mouseTray.Icon = Drawing.SystemIcons.Application; }
        try { SetTrayIcon(headphonesTray, "H"); }
        catch (Exception ex) { TelemetryLog.Write("App", $"g435_icon_failed {ex.GetType().Name}: {ex.Message}"); headphonesTray.Icon = Drawing.SystemIcons.Application; }
        mouseTray.Visible = true;
        headphonesTray.Visible = true;
        mouseTray.MouseMove += (_, _) => { if (mouseIconPoint is null) { mouseIconPoint = Forms.Cursor.Position; headphonesIconPoint ??= new Drawing.Point(mouseIconPoint.Value.X - 32, mouseIconPoint.Value.Y); SaveTrayPoints(); } ShowTrayCard(lastMouse, mouseHistory, "Мышь"); };
        headphonesTray.MouseMove += (_, _) => { if (headphonesIconPoint is null) { headphonesIconPoint = Forms.Cursor.Position; mouseIconPoint ??= new Drawing.Point(headphonesIconPoint.Value.X + 32, headphonesIconPoint.Value.Y); SaveTrayPoints(); } ShowTrayCard(lastHeadphones, headphonesHistory, "Наушники"); };
        trayCardTimer.Tick += (_, _) => { var p = Forms.Cursor.Position; if (Math.Abs(p.X - trayAnchor.X) > 36 || Math.Abs(p.Y - trayAnchor.Y) > 36) { trayCard.IsOpen = false; trayCardTimer.Stop(); } };
        tray.DoubleClick += (_, _) => TogglePopup();
        var menu = new Forms.ContextMenuStrip();
        headphonesTrayToggle = new Forms.ToolStripMenuItem("Показывать G435 в трее") { Checked = true, CheckOnClick = true };
        headphonesTrayToggle.CheckedChanged += (_, _) => headphonesTray.Visible = headphonesTrayToggle.Checked;
        menu.Items.Add(headphonesTrayToggle);
        menu.Items.Add("Обновить", null, async (_, _) => await RefreshAsync());
        var restartItem = menu.Items.Add("Критический перезапуск значков", null, (_, _) => App.RestartInTray());
        var exitItem = menu.Items.Add("Выход", null, (_, _) => System.Windows.Application.Current.Shutdown());
        menu.Opening += (_, _) => restartItem.Enabled = exitItem.Enabled = !checkingManualHeadphones;
        tray.ContextMenuStrip = menu; mouseTray.ContextMenuStrip = menu; headphonesTray.ContextMenuStrip = menu;
        EnsureStartupEntry();
        timer.Tick += async (_, _) =>
        {
            var now = DateTime.Now;
            TelemetryLog.Write("App", $"tick cached_g435={lastHeadphones?.Percent.ToString() ?? "none"} cached_mouse={lastMouse?.Percent.ToString() ?? "none"} g435_age_s={(lastFreshHeadphonesAt is null ? "none" : (now - lastFreshHeadphonesAt.Value).TotalSeconds.ToString("0"))} mouse_age_s={(lastFreshMouseAt is null ? "none" : (now - lastFreshMouseAt.Value).TotalSeconds.ToString("0"))} charging_inferred={headphonesCharging}");
            await RefreshAsync();
        };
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
        if (!await refreshLock.WaitAsync(0)) { TelemetryLog.Write("App", "poll_skipped_busy"); return; }
        try
        {
            TelemetryLog.Write("App", "poll_start");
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
                catch (Exception ex) { TelemetryLog.Write("App", $"windows_battery_read_failed name={device.Name} {ex.GetType().Name}: {ex.Message}"); }
            }
            var logitechTask = Task.Run(() => LogitechBatteryReader.Read().ToList());
            var g435Task = Task.Run(() => G435BatteryReader.Read().ToList());
            var acbTask = Task.Run(G435AcbBatteryReader.IsConnected);
            await Task.WhenAll(logitechTask, g435Task, acbTask);
            if (acbReceiverDetected != acbTask.Result)
                TelemetryLog.Write("G435", $"0acb detected={acbTask.Result}");
            if (acbReceiverDetected && !acbTask.Result)
            {
                manualHeadphones = null;
                manualHeadphonesAt = null;
            }
            acbReceiverDetected = acbTask.Result;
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
            TelemetryLog.Write("App", $"poll_result g435_raw={headphones?.Percent.ToString() ?? "none"} mouse_raw={mouse?.Percent.ToString() ?? "none"} mouse_charging={mouse?.Charging.ToString() ?? "none"}");
            if (headphones is not null)
            {
                lastFreshHeadphonesAt = DateTime.Now;
                DetectHeadphonesCharging(DateTime.Now, headphones.Percent);
                if (!headphonesCharging) lastHeadphones = new DeviceBattery(headphones.Name, SmoothPercent(headphonesHistory, headphones.Percent), headphones.Charging);
            }
            if (mouse is not null) { lastFreshMouseAt = DateTime.Now; lastMouse = new DeviceBattery(mouse.Name, SmoothPercent(mouseHistory, mouse.Percent), mouse.Charging); }
            var now = DateTime.Now;
            if (headphones is not null && !headphonesCharging && !headphones.Charging) AddSample(headphonesHistory, now, headphones.Percent);
            if (mouse is not null && !mouse.Charging) AddSample(mouseHistory, now, mouse.Percent);
            if ((now - lastHistorySave).TotalMinutes >= 1) SaveHistory(now);
            headphones = lastHeadphones;
            mouse = lastMouse;
            var showAcb = acbReceiverDetected && (lastFreshHeadphonesAt is null ||
                now - lastFreshHeadphonesAt.Value > TimeSpan.FromMinutes(2));
            HeadphonesName.Text = showAcb ? "Logitech G435 · 0ACB · ручной замер" : "Logitech G435";
            MouseName.Text = "Logitech G PRO X SUPERLIGHT";
            HeadphonesLevel.Text = !showAcb && headphones is not null ? $"{headphones.Percent}%" :
                manualHeadphones is null ? "—" : $"≈{manualHeadphones.Percent}%";
            MouseLevel.Text = mouse is null ? "—" : $"{mouse.Percent}%";
            if (headphonesCharging && !showAcb)
            {
                HeadphonesLevel.Text = "На зарядке";
            }
            HeadphonesState.Fill = !showAcb && headphones is null ?
                System.Windows.Media.Brushes.IndianRed : System.Windows.Media.Brushes.MediumSeaGreen;
            MouseState.Fill = mouse is null ? System.Windows.Media.Brushes.IndianRed : System.Windows.Media.Brushes.MediumSeaGreen;
            tray.Text = $"Наушники: {headphones?.Percent.ToString() ?? "—"}% | Мышь: {mouse?.Percent.ToString() ?? "—"}%";
        }
        catch (Exception ex) { TelemetryLog.Write("App", $"poll_failed {ex.GetType().Name}: {ex.Message}"); }
        finally { refreshLock.Release(); }
    }
    private static bool IsHeadphone(string name) => new[] { "head", "buds", "airpod", "sony", "jabra", "науш", "гарнит" }.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
    private static bool IsMouse(string name) => new[] { "mouse", "мыш", "logitech", "razer", "mx master" }.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
    private static void AddSample(List<ChargeSample> history, DateTime time, int percent) { history.Add(new(time, percent)); }
    private void DetectHeadphonesCharging(DateTime now, int percent)
    {
        recentHeadphoneReadings.Enqueue(new ChargeSample(now, percent));
        while (recentHeadphoneReadings.Count > 0 && (now - recentHeadphoneReadings.Peek().Time).TotalSeconds > 90)
            recentHeadphoneReadings.Dequeue();
        if (headphonesCharging)
        {
            chargingPeakPercent = Math.Max(chargingPeakPercent, percent);
            chargingDropReadings = percent <= chargingPeakPercent - 8 ? chargingDropReadings + 1 : 0;
            if (chargingDropReadings >= 3)
            {
                headphonesCharging = false;
                recentHeadphoneReadings.Clear();
                TelemetryLog.Write("App", $"g435_charging_inferred_end percent={percent} peak={chargingPeakPercent}");
            }
            return;
        }
        if (recentHeadphoneReadings.Count < 3) return;
        var readings = recentHeadphoneReadings.ToArray();
        var rising = readings[^1].Percent >= readings[^2].Percent && readings[^2].Percent >= readings[^3].Percent;
        if (rising && percent - readings.Min(s => s.Percent) >= 8)
        {
            headphonesCharging = true;
            chargingPeakPercent = percent;
            chargingDropReadings = 0;
            TelemetryLog.Write("App", $"g435_charging_inferred_start percent={percent} minimum={readings.Min(s => s.Percent)}");
        }
    }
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
        catch (Exception ex) { TelemetryLog.Write("App", $"history_load_failed {ex.GetType().Name}: {ex.Message}"); }
    }
    private void SaveHistory(DateTime now)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(historyFile)!);
            var temporaryFile = historyFile + ".save.tmp";
            using (var writer = new StreamWriter(temporaryFile, false))
            {
                writer.WriteLine("time;device;percent");
                foreach (var sample in headphonesHistory) writer.WriteLine($"{sample.Time:O};G435;{sample.Percent}");
                foreach (var sample in mouseHistory) writer.WriteLine($"{sample.Time:O};Mouse;{sample.Percent}");
            }
            File.Move(temporaryFile, historyFile, overwrite: true);
            lastHistorySave = now;
        }
        catch (Exception ex) { TelemetryLog.Write("App", $"history_save_failed {ex.GetType().Name}: {ex.Message}"); }
    }
    private static int SmoothPercent(List<ChargeSample> history, int current)
    {
        var recent = new List<int> { current };
        var previous = current;
        foreach (var sample in history.AsEnumerable().Reverse())
        {
            if ((DateTime.Now - sample.Time).TotalMinutes > 1 || Math.Abs(previous - sample.Percent) >= 8) break;
            recent.Add(sample.Percent);
            previous = sample.Percent;
            if (recent.Count >= 11) break;
        }
        return (int)Math.Round(recent.Average());
    }
    private static string FormatEstimate(List<ChargeSample> history, DeviceBattery battery, bool isMouse)
    {
        var rate = CalculateForecastRate(history, isMouse, out var hours, out var drop);
        if (rate is null) return $"Мало данных о разряде\nСнижение: {Math.Max(0, drop):0.#} п. п.";

        // Account for whole-percent readings and changes in usage.
        var margin = Math.Max((isMouse ? 1 : 2) / hours, rate.Value * 0.25);
        var lower = battery.Percent / (rate.Value + margin);
        var upper = battery.Percent / (rate.Value - margin);
        return $"≈ {lower:0.#}–{upper:0.#} ч\nРасход {rate:0.##}%/ч";
    }

    private static double? CalculateForecastRate(List<ChargeSample> history, bool isMouse, out double hours, out double drop)
    {
        if (!isMouse)
        {
            var recent = CalculateWindowRate(history, false, TimeSpan.FromMinutes(90), out hours, out drop);
            if (recent.HasValue) return recent;
        }
        return CalculateWindowRate(history, isMouse, TimeSpan.FromHours(isMouse ? 72 : 12), out hours, out drop);
    }

    private static double? CalculateWindowRate(List<ChargeSample> history, bool isMouse, TimeSpan window, out double hours, out double drop)
    {
        hours = 0;
        drop = 0;
        var cutoff = DateTime.Now - window;
        var samples = history.AsEnumerable().Reverse().TakeWhile(s => s.Time >= cutoff).Reverse().ToList();
        var start = 0;
        for (var i = 1; i <= samples.Count; i++)
        {
            if (i < samples.Count)
            {
                var gap = samples[i].Time - samples[i - 1].Time;
                var change = samples[i].Percent - samples[i - 1].Percent;
                if (gap.TotalSeconds > 0 && gap.TotalMinutes <= 2 && Math.Abs(change) < 8)
                    continue;
            }

            var duration = samples[i - 1].Time - samples[start].Time;
            if (duration.TotalMinutes >= 10)
            {
                var first = EndpointLevel(samples, start, i - 1, 1, isMouse);
                var last = EndpointLevel(samples, i - 1, start, -1, isMouse);
                var change = first - last;
                if (change <= (isMouse ? 25 : 40) * duration.TotalHours)
                {
                    hours += duration.TotalHours;
                    drop += change;
                }
            }
            start = i;
        }
        return hours >= 0.5 && drop >= (isMouse ? 3 : 4) ? drop / hours : null;
    }

    private static double EndpointLevel(List<ChargeSample> samples, int index, int limit, int step, bool isMouse)
    {
        if (isMouse) return samples[index].Percent;
        var levels = new List<int>();
        var time = samples[index].Time;
        for (var i = index; Math.Abs((samples[i].Time - time).TotalMinutes) <= 3; i += step)
        {
            levels.Add(samples[i].Percent);
            if (i == limit) break;
        }
        levels.Sort();
        return (levels[(levels.Count - 1) / 2] + levels[levels.Count / 2]) / 2.0;
    }
    private static double? CalculateOverallRate(List<ChargeSample> history)
    {
        if (history.Count < 2) return null;
        var samples = history.OrderBy(sample => sample.Time).ToList();
        double activeHours = 0;
        double netDrop = 0;
        var segmentStart = 0;
        for (var i = 1; i <= samples.Count; i++)
        {
            var boundary = i == samples.Count ||
                (samples[i].Time - samples[i - 1].Time).TotalMinutes > 2 ||
                samples[i].Percent - samples[i - 1].Percent >= 12;
            if (!boundary) continue;
            if (i - segmentStart >= 2)
            {
                var segment = samples.GetRange(segmentStart, i - segmentStart);
                var hours = (segment[^1].Time - segment[0].Time).TotalHours;
                var first = segment.Where(s => (s.Time - segment[0].Time).TotalMinutes <= 1).Select(s => s.Percent).Average();
                var last = segment.Where(s => (segment[^1].Time - s.Time).TotalMinutes <= 1).Select(s => s.Percent).Average();
                var drop = first - last;
                if (hours >= 0.5 && drop >= 3)
                {
                    activeHours += hours;
                    netDrop += drop;
                }
            }
            segmentStart = i;
        }
        if (activeHours < 1 || netDrop < 5) return null;
        var perHour = netDrop / activeHours;
        return perHour is > 0 and <= 25 ? perHour : null;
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
        var logsButton = new System.Windows.Controls.Button
        {
            Content = "Открыть папку с логами",
            Style = (Style)FindResource("RoundButton"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0)
        };
        logsButton.Click += (_, _) => OpenLogsFolder();
        panel.Children.Add(logsButton);
        var checkG435 = new System.Windows.Controls.Button
        {
            Content = "Проверить заряд G435 (0ACB)",
            Style = (Style)FindResource("RoundButton"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var manualStatus = new TextBlock
        {
            Text = ManualG435Status(),
            Foreground = System.Windows.Media.Brushes.LightGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0)
        };
        checkG435.Click += async (_, _) => await CheckManualG435Async(checkG435, manualStatus);
        panel.Children.Add(checkG435);
        panel.Children.Add(manualStatus);
        startupCheck.Checked += (_, _) => SetStartupEnabled(true); startupCheck.Unchecked += (_, _) => SetStartupEnabled(false);
        headphonesCheck.Checked += (_, _) => headphonesTray.Visible = true; headphonesCheck.Unchecked += (_, _) => headphonesTray.Visible = false;
        mouseCheck.Checked += (_, _) => mouseTray.Visible = true; mouseCheck.Unchecked += (_, _) => mouseTray.Visible = false;
        panel.Children.Add(new TextBlock { Text = "ШКАЛА В КВАДРАТЕ ТРЕЯ", FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), Margin = new Thickness(0, 18, 0, 9) });
        var scaleButtons = new List<(TrayScaleStyle Style, System.Windows.Controls.Button Button)>();
        foreach (var (style, label, description) in new[] {
            (TrayScaleStyle.Ruler, "Линейка", "Отметки через 20%, в конце — 90 и 95%"),
            (TrayScaleStyle.Segments, "Сегменты", "Десять блоков по 10%"),
            (TrayScaleStyle.Dots, "Точки", "Точки через каждые 10%"),
            (TrayScaleStyle.Focus, "Акцент", "Полоса с порогом низкого заряда") })
        {
            var preview = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            var caption = new StackPanel { Width = 285 };
            caption.Children.Add(new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold });
            caption.Children.Add(new TextBlock { Text = description, FontSize = 11, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), TextWrapping = TextWrapping.Wrap });
            preview.Children.Add(caption);
            var scale = new StackPanel();
            scale.Children.Add(new TextBlock { Text = "Пример · 53%", FontSize = 11, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)) });
            scale.Children.Add(CreateTrayScale(53, style));
            preview.Children.Add(scale);
            var button = new System.Windows.Controls.Button { Content = preview, Style = (Style)FindResource("RoundButton"), Height = 76, Margin = new Thickness(0, 0, 0, 7), HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left };
            scaleButtons.Add((style, button));
            panel.Children.Add(button);
            button.Click += (_, _) =>
            {
                selectedScaleStyle = style;
                SaveScaleStyle();
                trayCard.IsOpen = false;
                foreach (var item in scaleButtons)
                    item.Button.Background = new SolidColorBrush(item.Style == selectedScaleStyle ? System.Windows.Media.Color.FromRgb(50, 75, 110) : System.Windows.Media.Color.FromRgb(37, 53, 74));
            };
        }
        foreach (var item in scaleButtons)
            item.Button.Background = new SolidColorBrush(item.Style == selectedScaleStyle ? System.Windows.Media.Color.FromRgb(50, 75, 110) : System.Windows.Media.Color.FromRgb(37, 53, 74));
        panel.Children.Add(new TextBlock { Text = "ИСТОРИЯ ИЗМЕРЕНИЙ", FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), Margin = new Thickness(0, 17, 0, 7) });
        var resetHeadphones = new System.Windows.Controls.Button { Content = "Сбросить статистику наушников", Height = 38, Style = (Style)FindResource("RoundButton"), Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        var resetMouse = new System.Windows.Controls.Button { Content = "Сбросить статистику мыши", Height = 38, Style = (Style)FindResource("RoundButton"), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        resetHeadphones.Click += (_, _) => ResetHistory(headphonesHistory);
        resetMouse.Click += (_, _) => ResetHistory(mouseHistory);
        panel.Children.Add(resetHeadphones); panel.Children.Add(resetMouse);
        panel.Children.Add(new TextBlock { Text = "СТАТИСТИКА УСТРОЙСТВ", FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), Margin = new Thickness(0, 20, 0, 9) });
        panel.Children.Add(CreateStatisticsCard("Наушники · Logitech G435", headphonesHistory, false));
        panel.Children.Add(CreateStatisticsCard("Мышь · Logitech G PRO X SUPERLIGHT", mouseHistory, true));
        panel.Children.Add(new TextBlock { Text = "Часы — время измерений при работающем ПК. Сон устройства и полные циклы зарядки журнал не определяет.", FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
        var cleanup = GetCleanupPreview(DateTime.Now.AddDays(-30));
        var storage = new StackPanel();
        storage.Children.Add(new TextBlock { Text = "ХРАНЕНИЕ ИСТОРИИ", FontSize = 12, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), Margin = new Thickness(0, 0, 0, 10) });
        AddStatisticLine(storage, "Размер журнала", FormatSize(cleanup.TotalBytes));
        AddStatisticLine(storage, "Можно освободить", FormatSize(cleanup.RemovableBytes));
        storage.Children.Add(new TextBlock { Text = "Очистка оставит данные за последние 30 дней для обоих устройств. Автоматической очистки нет.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)), Margin = new Thickness(0, 8, 0, 12) });
        var trimButton = new System.Windows.Controls.Button { Content = "Оставить последние 30 дней", Height = 38, Style = (Style)FindResource("RoundButton"), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, IsEnabled = cleanup.RemovableBytes > 0 };
        trimButton.Click += (_, _) => TrimOldHistory();
        storage.Children.Add(trimButton);
        panel.Children.Add(new Border { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 45, 62)), BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(61, 77, 99)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16), Margin = new Thickness(0, 9, 0, 10), Child = storage });
        timer.Interval = TimeSpan.FromSeconds(1);
        var settingsGrid = new Grid { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(21, 30, 43)), Margin = new Thickness(12) };
        settingsGrid.Children.Add(new Border { BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(53, 66, 86)), BorderThickness = new Thickness(1) });
        settingsGrid.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = settingsGrid;
        back.Click += (_, _) => Content = mainView;
    }
    private string ManualG435Status() => manualHeadphonesAt is DateTime time
        ? $"Ручной замер в {time:HH:mm}: ≈{manualHeadphones!.Percent}%. Проверка может прервать звук."
        : "Проверка может на короткое время прервать звук и микрофон.";

    private async Task CheckManualG435Async(System.Windows.Controls.Button button, TextBlock status)
    {
        if (checkingManualHeadphones) return;
        checkingManualHeadphones = true;
        button.IsEnabled = false;
        status.Text = "Читаю заряд через приёмник 0ACB…";
        try
        {
            var millivolts = await Task.Run(G435AcbBatteryReader.ReadMillivolts);
            var percent = G435BatteryReader.VoltageToPercent(millivolts);
            manualHeadphones = new("Logitech G435", percent);
            manualHeadphonesAt = DateTime.Now;
            TelemetryLog.Write("G435", $"0acb battery={millivolts}mV => {percent}%");
            if (lastHeadphones is null) HeadphonesLevel.Text = $"≈{percent}%";
            status.Text = ManualG435Status();
        }
        catch (Exception ex)
        {
            TelemetryLog.Write("G435", $"0acb failed {ex.GetType().Name}: {ex.Message}");
            status.Text = ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
            checkingManualHeadphones = false;
        }
    }

    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(TelemetryLog.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(TelemetryLog.Folder)
            {
                UseShellExecute = true,
                Verb = "open"
            })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            System.Windows.MessageBox.Show(this, $"Не удалось открыть папку с логами. {ex.Message}",
                "ChargeDock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetHistory(List<ChargeSample> history)
    {
        var deviceName = ReferenceEquals(history, headphonesHistory) ? "наушников" : "мыши";
        var answer = System.Windows.MessageBox.Show($"Сбросить всю сохранённую статистику {deviceName}? Это действие нельзя отменить.", "Подтвердите сброс", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        history.Clear();
        SaveHistory(DateTime.Now);
        trayCard.IsOpen = false;
        trayCardDevice = null;
        if (!ReferenceEquals(Content, mainView)) Settings_Click(this, new RoutedEventArgs());
    }
    private (long TotalBytes, long RemovableBytes, int RemovableRows) GetCleanupPreview(DateTime cutoff)
    {
        if (!File.Exists(historyFile)) return (0, 0, 0);
        long removable = 0;
        var rows = 0;
        try
        {
            foreach (var line in File.ReadLines(historyFile).Skip(1))
            {
                var parts = line.Split(';');
                if (parts.Length != 3 || !DateTime.TryParse(parts[0], out var time) || time >= cutoff) continue;
                removable += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                rows++;
            }
            return (new FileInfo(historyFile).Length, removable, rows);
        }
        catch { return (0, 0, 0); }
    }
    private static string FormatSize(long bytes) => bytes >= 1_000_000 ? $"{bytes / 1_000_000d:0.##} МБ" : $"{bytes / 1_000d:0.#} КБ";
    private void TrimOldHistory()
    {
        var cutoff = DateTime.Now.AddDays(-30);
        var preview = GetCleanupPreview(cutoff);
        if (preview.RemovableRows == 0) return;
        var answer = System.Windows.MessageBox.Show($"Удалить {preview.RemovableRows:N0} старых записей за пределами последних 30 дней?\nОсвободится примерно {FormatSize(preview.RemovableBytes)}. Это действие нельзя отменить.", "Подтвердите очистку", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        var keptHeadphones = headphonesHistory.Where(s => s.Time >= cutoff).ToList();
        var keptMouse = mouseHistory.Where(s => s.Time >= cutoff).ToList();
        var temporaryFile = historyFile + ".tmp";
        try
        {
            using (var writer = new StreamWriter(temporaryFile, false, Encoding.UTF8))
            {
                writer.WriteLine("time;device;percent");
                foreach (var sample in keptHeadphones) writer.WriteLine($"{sample.Time:O};G435;{sample.Percent}");
                foreach (var sample in keptMouse) writer.WriteLine($"{sample.Time:O};Mouse;{sample.Percent}");
            }
            File.Move(temporaryFile, historyFile, true);
            headphonesHistory.Clear(); headphonesHistory.AddRange(keptHeadphones);
            mouseHistory.Clear(); mouseHistory.AddRange(keptMouse);
            lastHistorySave = DateTime.Now;
            trayCard.IsOpen = false;
            trayCardDevice = null;
            Settings_Click(this, new RoutedEventArgs());
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Не удалось очистить журнал: {ex.Message}", "ChargeDock", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    private static Border CreateStatisticsCard(string title, List<ChargeSample> history, bool isMouse)
    {
        var ordered = history.OrderBy(s => s.Time).ToList();
        double observedHours = 0;
        var chargeEvents = 0;
        DateTime? lastCharge = null;
        for (var i = 1; i < ordered.Count; i++)
        {
            var gap = (ordered[i].Time - ordered[i - 1].Time).TotalMinutes;
            if (gap > 0 && gap <= 2) observedHours += gap / 60;
            if (i < 5 || i + 4 >= ordered.Count) continue;
            if (gap <= 2 && ordered[i].Percent - ordered[i - 1].Percent < 10) continue;
            var before = ordered.Skip(i - 5).Take(5).Select(s => s.Percent).Order().ElementAt(2);
            var after = ordered.Skip(i).Take(5).Select(s => s.Percent).Order().ElementAt(2);
            if (after - before < 15 || (lastCharge is not null && (ordered[i].Time - lastCharge.Value).TotalMinutes < 30)) continue;
            chargeEvents++;
            lastCharge = ordered[i].Time;
        }
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White, Margin = new Thickness(0, 0, 0, 10) });
        AddStatisticLine(content, "Время наблюдения", $"{observedHours:0.0} ч");
        var recentRate = CalculateForecastRate(history, isMouse, out var forecastHours, out _);
        AddStatisticLine(content, "Расход для прогноза", recentRate is double r ? $"{r:0.##}%/ч · {forecastHours:0.#} ч наблюдений" : "пока нет данных");
        var overallRate = CalculateOverallRate(history);
        AddStatisticLine(content, "Средний расход за всё время", overallRate is double o ? $"{o:0.0}%/ч" : "пока нет данных");
        AddStatisticLine(content, "Обнаружено зарядок", chargeEvents.ToString());
        AddStatisticLine(content, "Измерений", ordered.Count.ToString("N0"));
        AddStatisticLine(content, "История с", ordered.Count == 0 ? "—" : ordered[0].Time.ToString("dd.MM.yyyy HH:mm"));
        return new Border { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 45, 62)), BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(61, 77, 99)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 10), Child = content };
    }
    private static void AddStatisticLine(StackPanel panel, string label, string value)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)) });
        var number = new TextBlock { Text = value, Foreground = System.Windows.Media.Brushes.White, FontWeight = FontWeights.SemiBold };
        Grid.SetColumn(number, 1); row.Children.Add(number); panel.Children.Add(row);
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
        var isMouse = name == "Мышь";
        var lastReading = isMouse ? lastFreshMouseAt : lastFreshHeadphonesAt;
        var stale = lastReading is null || DateTime.Now - lastReading.Value > TimeSpan.FromMinutes(2);
        var acbMode = !isMouse && stale && acbReceiverDetected;
        if (acbMode) battery = manualHeadphones;
        var charging = !stale && (battery?.Charging == true || (!isMouse && headphonesCharging));
        var stack = new System.Windows.Controls.StackPanel { Width = 134, VerticalAlignment = VerticalAlignment.Top };
        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = name, Foreground = System.Windows.Media.Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = charging ? "Заряжается" : battery is null ? "—" : $"{battery.Percent}%", Foreground = System.Windows.Media.Brushes.White, FontSize = charging ? 20 : 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0) });
        var detail = acbMode ? (manualHeadphonesAt is null ? "0ACB · проверка в настройках" :
            $"Ручной замер в {manualHeadphonesAt:HH:mm}") :
            charging ? "Прогноз после зарядки" :
            battery is null ? "Нет данных от устройства" :
            stale ? "Последний замер · нет связи" : FormatEstimate(history, battery, isMouse);
        stack.Children.Add(new System.Windows.Controls.TextBlock { Text = detail, Foreground = System.Windows.Media.Brushes.LightGray, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), MaxHeight = 40, TextWrapping = TextWrapping.Wrap });
        if (battery is not null && !charging) stack.Children.Add(CreateTrayScale(battery.Percent, selectedScaleStyle));
        trayCard.Child = new System.Windows.Controls.Border { Width = 160, Height = 160, Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 30, 44)), BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 90, 120)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = stack };
        var cursor = Forms.Cursor.Position; trayAnchor = cursor; trayCardDevice = name;
        trayCard.HorizontalOffset = SystemParameters.WorkArea.Right - 285;
        trayCard.VerticalOffset = SystemParameters.WorkArea.Bottom - 165;
        trayCard.IsOpen = true; trayCardTimer.Start();
    }
    private void LoadScaleStyle()
    {
        try { if (Enum.TryParse<TrayScaleStyle>(File.ReadAllText(scaleStyleFile).Trim(), out var style)) selectedScaleStyle = style; }
        catch { selectedScaleStyle = TrayScaleStyle.Ruler; }
    }
    private void SaveScaleStyle()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(scaleStyleFile)!); File.WriteAllText(scaleStyleFile, selectedScaleStyle.ToString()); }
        catch { }
    }
    private static Canvas CreateTrayScale(int percent, TrayScaleStyle style)
    {
        const double width = 128;
        static double Position(double value) => 3 + width * Math.Clamp(value, 0, 100) / 100;
        var canvas = new Canvas { Width = 134, Height = 27, Margin = new Thickness(0, 2, 0, 0) };
        var blue = new SolidColorBrush(System.Windows.Media.Color.FromRgb(119, 182, 255));
        var muted = new SolidColorBrush(System.Windows.Media.Color.FromRgb(89, 109, 137));
        if (style == TrayScaleStyle.Segments)
        {
            for (var i = 0; i < 10; i++)
            {
                var segment = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = i * 10 < percent ? blue : muted };
                Canvas.SetLeft(segment, 3 + i * 13); Canvas.SetTop(segment, 3); canvas.Children.Add(segment);
            }
            AddScaleLabel(canvas, "0", 2); AddScaleLabel(canvas, "50", 59); AddScaleLabel(canvas, "100", 113);
            return canvas;
        }
        if (style == TrayScaleStyle.Dots)
        {
            for (var i = 0; i <= 10; i++)
            {
                var circle = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = i * 10 <= percent ? blue : muted };
                Canvas.SetLeft(circle, Position(i * 10) - 3.5); Canvas.SetTop(circle, 5); canvas.Children.Add(circle);
            }
            AddScaleLabel(canvas, "0", 2); AddScaleLabel(canvas, "50", 59); AddScaleLabel(canvas, "100", 113);
            return canvas;
        }
        if (style == TrayScaleStyle.Focus)
        {
            var focusTrack = new Border { Width = 128, Height = 9, CornerRadius = new CornerRadius(5), Background = muted };
            Canvas.SetLeft(focusTrack, 3); Canvas.SetTop(focusTrack, 4); canvas.Children.Add(focusTrack);
            var filled = new Border { Width = Math.Max(0, width * Math.Clamp(percent, 0, 100) / 100), Height = 9, CornerRadius = new CornerRadius(5), Background = blue };
            Canvas.SetLeft(filled, 3); Canvas.SetTop(filled, 4); canvas.Children.Add(filled);
            canvas.Children.Add(new System.Windows.Shapes.Line { X1 = Position(20), X2 = Position(20), Y1 = 2, Y2 = 15, Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 152, 114)), StrokeThickness = 1.5 });
            var marker = new System.Windows.Shapes.Ellipse { Width = 11, Height = 11, Fill = System.Windows.Media.Brushes.White };
            Canvas.SetLeft(marker, Position(percent) - 5.5); Canvas.SetTop(marker, 3); canvas.Children.Add(marker);
            AddScaleLabel(canvas, "20", Position(20) - 8); AddScaleLabel(canvas, "100", 113);
            return canvas;
        }
        var track = new System.Windows.Shapes.Line { X1 = 3, X2 = 131, Y1 = 8, Y2 = 8, Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(89, 109, 137)), StrokeThickness = 2 };
        canvas.Children.Add(track);
        foreach (var value in new[] { 0, 20, 40, 60, 80, 90, 95, 100 })
            canvas.Children.Add(new System.Windows.Shapes.Line { X1 = Position(value), X2 = Position(value), Y1 = 4, Y2 = 12, Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(155, 178, 207)), StrokeThickness = 1 });
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(119, 182, 255)), Stroke = System.Windows.Media.Brushes.White, StrokeThickness = 1 };
        Canvas.SetLeft(dot, Position(percent) - 4.5); Canvas.SetTop(dot, 3.5); canvas.Children.Add(dot);
        foreach (var (value, label, offset) in new[] { (0, "0", -1d), (20, "20", -7d), (40, "40", -7d), (60, "60", -7d), (80, "80", -7d), (100, "100", -17d) })
        {
            var text = new TextBlock { Text = label, FontSize = 9, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)) };
            Canvas.SetLeft(text, Position(value) + offset); Canvas.SetTop(text, 15); canvas.Children.Add(text);
        }
        return canvas;
    }
    private static void AddScaleLabel(Canvas canvas, string label, double x)
    {
        var text = new TextBlock { Text = label, FontSize = 9, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(175, 190, 208)) };
        Canvas.SetLeft(text, x); Canvas.SetTop(text, 15); canvas.Children.Add(text);
    }
    private void LoadTrayPoints()
    {
        try { if (!File.Exists(trayPositionFile)) return; var p = File.ReadAllText(trayPositionFile).Split(';'); if (p.Length == 4 && int.TryParse(p[0], out var mx) && int.TryParse(p[1], out var my) && int.TryParse(p[2], out var hx) && int.TryParse(p[3], out var hy)) { mouseIconPoint = new Drawing.Point(mx, my); headphonesIconPoint = new Drawing.Point(hx, hy); } } catch { }
    }
    private void SaveTrayPoints()
    {
        try { if (mouseIconPoint is not Drawing.Point m || headphonesIconPoint is not Drawing.Point h) return; Directory.CreateDirectory(Path.GetDirectoryName(trayPositionFile)!); File.WriteAllText(trayPositionFile, $"{m.X};{m.Y};{h.X};{h.Y}"); } catch { }
    }
    private static void SetTrayIcon(Forms.NotifyIcon icon, string letter)
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using var graphics = Drawing.Graphics.FromImage(bitmap);
        graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(Drawing.Color.Transparent);
        var customPath = Path.Combine(AppContext.BaseDirectory, "assets", letter == "M" ? "mouse-tray.png" : "headphones-tray.png");
        using var background = new Drawing.SolidBrush(Drawing.Color.FromArgb(235, 25, 34, 48));
        graphics.FillEllipse(background, 1, 1, 30, 30);
        using var pen = new Drawing.Pen(Drawing.Color.FromArgb(235, 224, 232, 242), 2.1f) { StartCap = Drawing.Drawing2D.LineCap.Round, EndCap = Drawing.Drawing2D.LineCap.Round };
        if (letter == "M") { graphics.DrawArc(pen, 9, 5, 14, 22, 180, 180); graphics.DrawArc(pen, 9, 5, 14, 22, 0, 180); graphics.DrawLine(pen, 16, 6, 16, 14); }
        else { graphics.DrawArc(pen, 7, 5, 18, 19, 180, 180); graphics.DrawLine(pen, 7, 15, 7, 23); graphics.DrawLine(pen, 25, 15, 25, 23); graphics.DrawArc(pen, 4, 18, 7, 7, 90, 180); graphics.DrawArc(pen, 21, 18, 7, 7, 270, 180); }
        if (File.Exists(customPath)) using (var replacement = Drawing.Image.FromFile(customPath)) graphics.DrawImage(replacement, 4, 4, 24, 24);
        var handle = bitmap.GetHicon();
        try
        {
            using var temporaryIcon = Drawing.Icon.FromHandle(handle);
            icon.Icon = (Drawing.Icon)temporaryIcon.Clone();
        }
        finally { DestroyIcon(handle); }
    }
    protected override void OnClosed(EventArgs e) { tray.Visible = false; mouseTray.Visible = false; headphonesTray.Visible = false; tray.Dispose(); mouseTray.Dispose(); headphonesTray.Dispose(); base.OnClosed(e); }
    private record DeviceBattery(string Name, int Percent, bool Charging = false);
    private record ChargeSample(DateTime Time, int Percent);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
