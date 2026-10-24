using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading;
using MinecraftTouch.Models;
using MinecraftTouch.Services;

namespace MinecraftTouch.Views;

public sealed class WindowRow : INotifyPropertyChanged
{
    public GameProcessInfo Info { get; }
    public string Title => Info.VersionId;
    public string Detail => $"{Info.ProcessName}  ·  PID {Info.Pid}";
    public string? Error => TouchOverlayService.GetStatus(Info).Error;
    public string Status => TouchOverlayService.GetStatus(Info).State switch
    {
        TouchOverlayState.Starting => "正在开启…", TouchOverlayState.Enabled => "已开启",
        TouchOverlayState.Failed => "开启失败", _ => "未开启"
    };
    public WindowRow(GameProcessInfo info) => Info = info;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

public partial class MainWindow : Window
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private HwndSource? _windowSource;
    private readonly List<WindowRow> _known = new();
    private readonly ObservableCollection<WindowRow> _visible = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Stopwatch _usageClock = Stopwatch.StartNew();
    private double _lastUsageSample;
    private double _unsavedSeconds;
    private bool _scanInProgress;
    private bool _closing;
    private bool _ready;
    private readonly NotificationService _notifications = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<GameProcessInfo, TouchOverlayState> _lastStates = new();
    private readonly HashSet<(int Pid, long Started)> _handledProcesses = new();
    private bool _checkingUpdate;
    private string? _updateUrl;

    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        WindowList.ItemsSource = _visible;
        VersionFooterText.Text = $"v{App.Version}  /  by xztx127";
        VersionBadgeText.Text = "v" + App.Version;
        TitleVersionText.Text = "v" + App.Version;
        UpdateStatusText.Text = $"当前版本 {App.Version} · GitHub 正式版更新";
        UpdateThemeButton();
        TouchOverlayService.Changed += Overlay_Changed;
        _timer.Tick += async (_, _) => { CountUsage(); await RefreshAsync(); };
        Loaded += async (_, _) =>
        {
            MotionService.Enter(Shell);
            _timer.Start(); await RefreshAsync();
            if (!_closing && SettingsStore.Current.CheckUpdatesOnStartup) await CheckUpdatesAsync();
        };
        Closing += OnClosing;
        StateChanged += (_, _) => UpdateWindowStateIcon();
        UpdateWindowStateIcon();
        _ready = true;
        UpdateRows();
        UpdatePreferenceSummary();
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _windowSource?.AddHook(MainWindowProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        _windowSource?.RemoveHook(MainWindowProc);
        _windowSource = null;
        base.OnClosed(e);
    }

    private IntPtr MainWindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmGetMinMaxInfo || lParam == IntPtr.Zero) return IntPtr.Zero;

        // WindowStyle=None + WindowChrome 在最大化时不能依赖 WPF 的默认非客户区计算。
        // 直接按当前显示器的工作区限制最大化矩形，避免标题栏/正文被屏幕边缘或任务栏裁掉。
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return IntPtr.Zero;
        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo)) return IntPtr.Zero;

        var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var work = monitorInfo.Work;
        var bounds = monitorInfo.Monitor;
        info.MaxPosition.X = work.Left - bounds.Left;
        info.MaxPosition.Y = work.Top - bounds.Top;
        info.MaxSize.X = work.Right - work.Left;
        info.MaxSize.Y = work.Bottom - work.Top;
        info.MaxTrackSize = info.MaxSize;
        Marshal.StructureToPtr(info, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    private void UpdateWindowStateIcon()
    {
        if (MaximizeIcon == null || RestoreIcon == null) return;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeIcon.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreIcon.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateThemeButton() => ThemeButton.Content = SettingsStore.Current.DarkMode ? "☀  浅色" : "☾  深色";
    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.Current.DarkMode = !SettingsStore.Current.DarkMode;
        ThemeService.Apply(SettingsStore.Current.DarkMode);
        UpdateThemeButton(); SavePreferences();
    }
    private void SavePreferences()
    {
        StatusText.Text = SettingsStore.TrySave()
            ? "设置已保存。"
            : "设置保存失败：" + SettingsStore.LastSaveError;
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async Task RefreshAsync()
    {
        if (_scanInProgress || _closing) return;
        _scanInProgress = true;
        try
        {
            var candidates = await Task.Run(GameWindowDiscovery.Scan);
            if (_closing) return;
            foreach (var row in _known.Where(r => r.Info.HasExited).ToList())
            {
                TouchOverlayService.Detach(row.Info);
                _known.Remove(row); _visible.Remove(row); _lastStates.Remove(row.Info); row.Info.Dispose();
            }
            foreach (var candidate in candidates)
            {
                var row = _known.FirstOrDefault(r => r.Info.Pid == candidate.Pid && r.Info.WindowHandle == candidate.Handle);
                if (row != null)
                {
                    row.Info.VersionId = candidate.Title;
                    row.Info.IsLikelyMinecraft = candidate.Likely;
                }
                else
                {
                    try { _known.Add(new WindowRow(new GameProcessInfo(candidate.Pid, candidate.Handle, candidate.Title, candidate.ProcessName, candidate.Likely))); }
                    catch { /* Process closed between scan and merge. */ }
                }
            }
            UpdateRows();
            ProcessStartupRules();
        }
        catch (Exception ex) { AppLog.Write(ex.ToString()); StatusText.Text = "刷新窗口失败，可点击刷新重试。"; }
        finally { _scanInProgress = false; }
    }
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (_ready) UpdateRows(); }
    private void Selection_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) RefreshActions(); }
    private void Overlay_Changed()
    {
        if (_closing || !_ready) return;
        foreach (var row in _known)
        {
            var state = TouchOverlayService.GetStatus(row.Info).State;
            _lastStates.TryGetValue(row.Info, out var previous);
            _lastStates[row.Info] = state;
            if (state == previous) continue;
            if (state == TouchOverlayState.Enabled) _notifications.Show("触屏模式已开启", row.Title);
            else if (state == TouchOverlayState.Failed) _notifications.Show("触屏模式开启失败", row.Error ?? row.Title, true);
            else if (state == TouchOverlayState.Disabled && previous == TouchOverlayState.Enabled) _notifications.Show("触屏模式已关闭", row.Title);
        }
        UpdateRows();
    }
    private void UpdateRows()
    {
        if (!_ready) return;
        var shown = _known.Where(r => !r.Info.HasExited && (ShowAllCheck.IsChecked == true || r.Info.IsLikelyMinecraft ||
            TouchOverlayService.GetStatus(r.Info).State is TouchOverlayState.Enabled or TouchOverlayState.Starting)).ToList();
        foreach (var row in _visible.Where(r => !shown.Contains(r)).ToList()) _visible.Remove(row);
        foreach (var row in shown)
        {
            if (!_visible.Contains(row)) _visible.Add(row);
            row.Refresh();
        }
        if (WindowList.SelectedItem == null && _visible.Count == 1) WindowList.SelectedIndex = 0;
        EmptyHint.Visibility = _visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var enabled = _known.Count(r => TouchOverlayService.GetStatus(r.Info).State == TouchOverlayState.Enabled);
        SummaryText.Text = $"可选窗口 {_visible.Count} 个  ·  触摸板已开启 {enabled} 个";
        RecommendationBanner.Visibility = SettingsStore.Current.ShouldRecommend(DateTime.UtcNow) ? Visibility.Visible : Visibility.Collapsed;
        RefreshActions();
    }
    private void RefreshActions()
    {
        var row = WindowList.SelectedItem as WindowRow;
        var running = row != null && !row.Info.HasExited;
        var state = row == null ? TouchOverlayState.Disabled : TouchOverlayService.GetStatus(row.Info).State;
        EnableButton.IsEnabled = running && (state is TouchOverlayState.Disabled or TouchOverlayState.Failed);
        DisableButton.IsEnabled = running && (state is TouchOverlayState.Enabled or TouchOverlayState.Starting);
        DisableButton.Content = state == TouchOverlayState.Starting ? "取消开启" : "关闭触屏模式";
        FocusButton.IsEnabled = running;
    }
    private void Enable_Click(object sender, RoutedEventArgs e)
    {
        if (WindowList.SelectedItem is not WindowRow row || row.Info.HasExited) return;
        try
        {
            TouchOverlayService.Attach(row.Info, SettingsStore.Current);
            GameWindowDiscovery.Focus(row.Info.WindowHandle);
            StatusText.Text = "已请求开启。若按键无响应，请确认工具与游戏权限一致，并使用窗口或无边框模式。";
        }
        catch (Exception ex) { AppLog.Warn("触摸板开启失败：" + ex.Message); }
        UpdateRows();
    }
    private void Disable_Click(object sender, RoutedEventArgs e)
    {
        if (WindowList.SelectedItem is WindowRow row) TouchOverlayService.Detach(row.Info);
        UpdateRows();
    }
    private void Focus_Click(object sender, RoutedEventArgs e)
    {
        if (WindowList.SelectedItem is WindowRow row && !row.Info.HasExited) GameWindowDiscovery.Focus(row.Info.WindowHandle);
    }
    private void Layout_Click(object sender, RoutedEventArgs e) => new TouchControlsSettingsWindow { Owner = this }.ShowDialog();
    private void CountUsage()
    {
        var now = _usageClock.Elapsed.TotalSeconds;
        var elapsed = Math.Min(3, Math.Max(0, now - _lastUsageSample));
        _lastUsageSample = now;
        var foreground = GameWindowDiscovery.GetForegroundWindow();
        if (!_known.Any(r => r.Info.WindowHandle == foreground && TouchOverlayService.GetStatus(r.Info).State == TouchOverlayState.Enabled)) return;
        SettingsStore.Current.ActiveSeconds += elapsed;
        _unsavedSeconds += elapsed;
        if (_unsavedSeconds >= 30) { SettingsStore.TrySave(); _unsavedSeconds = 0; }
    }
    private void MoreFeatures_Click(object sender, RoutedEventArgs e)
    {
        const string message =
            "体验更多功能需要下载作者本人的 XCL 启动器。\n\n" +
            "XCL 已内置集成触屏模式，还有更多功能等你！\n\n" +
            "项目官网：xcl.xztx127.dpdns.org\n\n" +
            "是否现在打开项目官网？";
        if (MessageBox.Show(this, message, "体验更多功能", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            OpenLauncherWebsite();
    }
    private void Download_Click(object sender, RoutedEventArgs e) => OpenLauncherWebsite();
    private void OpenLauncherWebsite()
    {
        try { Process.Start(new ProcessStartInfo("https://xcl.xztx127.dpdns.org") { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Warn("无法打开浏览器，请手动访问 https://xcl.xztx127.dpdns.org\n" + ex.Message); }
    }
    private void Snooze_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.Current.RecommendationSnoozedUntilUtcTicks = DateTime.UtcNow.AddDays(7).Ticks;
        SavePreferences(); UpdateRows();
    }
    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        SettingsStore.Current.RecommendationDismissed = true;
        SavePreferences(); UpdateRows();
    }
    private void UpdatePreferenceSummary()
    {
        var cfg = SettingsStore.Current;
        ParameterSummary.Text = $"按键 {cfg.TouchOverlayButtonScale:F2}×  ·  不透明度 {cfg.TouchOverlayOpacityPercent:0.##}%  ·  灵敏度 {cfg.TouchOverlayLookSensitivity:F2}";
        RuleSummary.Text = $"{cfg.InstanceRules.Count(r => r.Behavior != StartupBehavior.Disabled)} 条启用的启动规则  ·  通知{(cfg.NotificationsEnabled ? "已开启" : "已关闭")}  ·  动画{(cfg.AnimationsEnabled ? "已开启" : "已关闭")}";
    }
    private void Preferences_Click(object sender, RoutedEventArgs e)
    {
        var selected = (WindowList.SelectedItem as WindowRow)?.Info;
        if (new PreferencesWindow(selected) { Owner = this }.ShowDialog() != true) return;
        _notifications.ApplyPreference(); UpdatePreferenceSummary();
        StatusText.Text = "设置已保存并应用；新启动规则会在下次发现匹配进程时生效。";
    }
    private void ProcessStartupRules()
    {
        foreach (var row in _known.ToList())
        {
            if (_closing || row.Info.HasExited) continue;
            var rule = SettingsStore.Current.InstanceRules.FirstOrDefault(r => r.Matches(row.Info.ProcessName, row.Title));
            if (rule == null) continue;
            long started;
            try { started = row.Info.Process.StartTime.ToUniversalTime().Ticks; }
            catch { continue; }
            if (!_handledProcesses.Add((row.Info.Pid, started))) continue;
            if (TouchOverlayService.GetStatus(row.Info).State is TouchOverlayState.Enabled or TouchOverlayState.Starting) continue;
            var accepted = rule.Behavior == StartupBehavior.Automatic || MessageBox.Show(this,
                $"发现匹配的实例：{row.Title}\n{row.Detail}\n\n是否为这个进程开启触屏模式？选择“否”后，本次进程运行期间不会再次询问。",
                "实例启动联动", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!accepted || _closing || row.Info.HasExited) continue;
            TouchOverlayService.Attach(row.Info, SettingsStore.Current);
        }
    }
    private void AuthorWebsite_Click(object sender, RoutedEventArgs e) => OpenUrl("https://xztx127.dpdns.org");
    private void ProjectWebsite_Click(object sender, RoutedEventArgs e) => OpenUrl("https://t.xztx127.dpdns.org");
    private void OpenUpdate_Click(object sender, RoutedEventArgs e) { if (_updateUrl != null) OpenUrl(_updateUrl); }
    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Warn("无法打开浏览器，请手动访问 " + url + "\n" + ex.Message); }
    }
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync();
    private async Task CheckUpdatesAsync()
    {
        if (_checkingUpdate || _closing) return;
        _checkingUpdate = true; CheckUpdateButton.IsEnabled = false; CheckUpdateButton.Content = "检查中…";
        UpdateStatusText.Text = "正在连接 GitHub…";
        try
        {
            var result = await UpdateService.CheckAsync(_lifetime.Token);
            if (_closing) return;
            UpdateStatusText.Text = result.Message;
            if (result.Available)
            {
                _updateUrl = result.Url; OpenUpdateButton.Visibility = Visibility.Visible;
                ReleaseNotesText.Text = string.IsNullOrWhiteSpace(result.Notes) ? "发布者尚未填写更新说明。" : result.Notes;
                ReleaseNotesText.Visibility = Visibility.Visible;
                _notifications.Show("MinecraftTouch 有新版本", result.Message);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _checkingUpdate = false;
            if (!_closing) { CheckUpdateButton.IsEnabled = true; CheckUpdateButton.Content = "检查更新"; }
        }
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        CountUsage(); _closing = true; _timer.Stop();
        _lifetime.Cancel(); _notifications.Dispose();
        TouchOverlayService.Changed -= Overlay_Changed;
        TouchOverlayService.CloseAll();
        TouchMousePromotionFilter.Disable();
        SettingsStore.TrySave();
        foreach (var row in _known) row.Info.Dispose();
        _known.Clear();
    }
}
