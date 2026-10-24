using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MinecraftTouch.Services;
using MinecraftTouch.Models;

namespace MinecraftTouch.Views;

/// <summary>
/// 不抢焦点的游戏触屏悬浮层。菜单使用绝对定位和完整鼠标按下/移动/抬起，
/// 游戏视角只使用手指的相对位移。操作中的触点保持原模式，空闲时才确认菜单切换。
/// </summary>
public partial class TouchOverlayWindow : Window
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WM_SETCURSOR = 0x0020;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_POINTERACTIVATE = 0x024B;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private readonly IntPtr _gameHwnd;
    private GameInputBackend _backend;
    private GameInputBackendKind _backendPreference;
    private IntPtr _overlayHwnd;
    private HwndSource? _source;
    private readonly DispatcherTimer _followTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly HashSet<ushort> _heldKeys = new();
    private readonly HashSet<TouchInputInjector.MouseButton> _heldButtons = new();
    private readonly Dictionary<ushort, int> _keyReferences = new();
    private readonly Dictionary<TouchInputInjector.MouseButton, int> _buttonReferences = new();
    private readonly Dictionary<Border, (ushort[] Keys, TouchInputInjector.MouseButton? Button)> _activeBindings = new();
    private double _buttonScale;
    private TouchpadPreferences _preferences = new();
    private bool _releasingHeld;
    private bool _settingsOpen;
    private long _menuTransitionUntil;
    private readonly Dictionary<int, (TouchDevice Device, Border Key)> _touchKeys = new();
    private readonly List<Border> _keys = new();
    private Border? _mouseKey;
    private (int Left, int Top, int Width, int Height)? _lastClientBounds;
    private long _foregroundLostSince = -1;
    private const int ForegroundLossGraceMilliseconds = 450;

    // 光标探测最多同时进行一次，且只在后台等待游戏；绝不从触摸事件里同步询问游戏。
    private bool _cursorProbePending;
    private long _nextCursorProbeAt;
    private int _inputGeneration;
    private long _modeChangeAllowedAfter;
    private const int ContactSettleMilliseconds = 180;
    private readonly GameInputModeTracker _inputMode = new();

    // 一根手指负责菜单指针/视角，其他手指仍可独立按住虚拟键。
    private TouchDevice? _viewTouch;
    private Point _viewDragStart;
    private Point _viewDragLast;
    private DateTime _viewDragTime;
    private bool _viewDragMoved;
    private bool _viewDragIsMenu;
    private bool _menuPointerDown;
    private Point _menuPointerScreen;
    private bool _menuCarryDrag;
    // 初始为菜单态；未知采样保留原状态。只有确认抓取视角后才显示世界控制按钮。
    private bool IsMenuMode => _inputMode.IsMenu;
    private bool NativeMenuPassThrough => !_hidden && IsMenuMode && _backend.NativeMenuTouch;
    private bool _hidden;
    private bool _closingDown;
    private double _sensitivity;
    private double _lookRemainderX;
    private double _lookRemainderY;

    private bool HasActiveContact => _viewTouch != null || _touchKeys.Count != 0 || _mouseKey != null;

    private bool IsGameForeground => _gameHwnd != IntPtr.Zero &&
        GetForegroundWindow() == _gameHwnd && !IsIconic(_gameHwnd);

    public TouchOverlayWindow(IntPtr gameHwnd, double buttonScale, double opacityPercent, double sensitivity)
    {
        InitializeComponent();
        _gameHwnd = gameHwnd;
        _backendPreference = SettingsStore.Current.InputBackend;
        _backend = GameInputBackend.Create(gameHwnd, _backendPreference);
        _sensitivity = sensitivity <= 0 ? 1.4 : sensitivity;
        _buttonScale = !Compatibility.IsFinite(buttonScale) || buttonScale <= 0 ? 1.0 : buttonScale;
        RootGrid.Opacity = Compatibility.Clamp(opacityPercent <= 0 ? 85 : opacityPercent, 20, 100) / 100.0;

        RestoreKey.Tag = new TouchControlDefinition { Id = "restore", Mode = TouchControlMode.Command, Binding = "SHOW" };
        HookKey(RestoreKey);
        RebuildControls();
        ControlCanvas.SizeChanged += (_, _) => PositionControls();
        TouchControlSettingsService.Changed += OnControlsChanged;
        ViewPad.TouchDown += ViewPad_TouchDown;
        ViewPad.TouchMove += ViewPad_TouchMove;
        ViewPad.TouchUp += ViewPad_TouchUp;
        ViewPad.LostTouchCapture += ViewPad_LostTouchCapture;
        ApplyOverlayVisibility();

        _followTimer.Tick += (_, _) => FollowGameWindow();
        Loaded += (_, _) => { FollowGameWindow(); _followTimer.Start(); };
        Closed += (_, _) => Teardown();
    }

    public void ApplySettings(ToolSettings settings)
    {
        if (_closingDown) return;
        ReleaseHeld();
        if (_backendPreference != settings.InputBackend)
        {
            _backendPreference = settings.InputBackend;
            _backend = GameInputBackend.Create(_gameHwnd, _backendPreference);
        }
        _preferences = settings.Touchpad.Copy();
        _buttonScale = settings.TouchOverlayButtonScale;
        _sensitivity = settings.TouchOverlayLookSensitivity;
        RootGrid.Opacity = settings.TouchOverlayOpacityPercent / 100;
        RebuildControls();
    }
    private SolidColorBrush KeyBackground() => new(Color.FromArgb((byte)(_preferences.KeyFillOpacity * 2.55), 18, 30, 44));
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _overlayHwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLong(_overlayHwnd, GWL_EXSTYLE);
        SetWindowLong(_overlayHwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED);
        _source = HwndSource.FromHwnd(_overlayHwnd);
        _source?.AddHook(WindowProc);
        ApplyOverlayVisibility();
    }

    /// <summary>只在空闲后台读取前台游戏的光标和约束；不从触摸事件中等待游戏。</summary>
    private bool? ReadGameCursorMode()
    {
        if (!IsGameForeground) return null;
        var mode = _backend.ReadMenuMode();
        return IsGameForeground ? mode : null;
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message is WM_MOUSEACTIVATE or WM_POINTERACTIVATE)
        {
            handled = true;
            return new IntPtr(3); // MA_NOACTIVATE / PA_NOACTIVATE，保留输入但不抢焦点。
        }
        if (message == WM_SETCURSOR)
        {
            // 保留游戏设置的光标。每次鼠标位移都会产生此消息，不能在这里跨进程等待，
            // 也不能让 WPF 临时设置的箭头被误判为打开了菜单。
            handled = true;
            return new IntPtr(1);
        }
        if (!TouchInputInjector.IsMouseMessage(message)) return IntPtr.Zero;

        // 低级钩子尚未就绪时仍拦住触摸提升消息，防止一个触点又被当成鼠标点一次。
        if (TouchInputInjector.IsTouchPromotedMouseMessage)
        {
            handled = true;
            return IntPtr.Zero;
        }

        var injected = TouchInputInjector.IsInjectedMouseMessage;
        if (injected)
        {
            // SendInput 鼠标输入也会命中置顶的悬浮层。必须在 WPF 处理前截住并转给游戏，
            // 否则一次模拟点击会再次触发虚拟键/拖动，形成重复点击甚至输入循环。
            if (IsGameForeground)
                TouchInputInjector.ForwardMouseMessage(hwnd, _gameHwnd, message, wParam, lParam);
            handled = true;
        }
        else if (!_hidden && IsGameForeground &&
            TouchInputInjector.TryGetMouseMessagePosition(hwnd, message, lParam, out var x, out var y) &&
            ReferenceEquals(InputHitTest(PointFromScreen(new Point(x, y))), ViewPad))
        {
            // 外接鼠标在画面区域直接使用原来的鼠标消息，不把鼠标移动再模拟成第二份视角位移。
            TouchInputInjector.ForwardMouseMessage(hwnd, _gameHwnd, message, wParam, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void FollowGameWindow()
    {
        if (_closingDown || _settingsOpen) return;
        if (_gameHwnd == IntPtr.Zero || !IsWindow(_gameHwnd)) { Close(); return; }
        var foreground = GetForegroundWindow();
        var now = Compatibility.TickCount64;
        if (IsIconic(_gameHwnd))
        {
            _foregroundLostSince = -1;
            HideForForegroundLoss();
            return;
        }

        if (foreground == IntPtr.Zero)
        {
            // 未知前台不等于游戏失焦；全屏重建较慢时也保留已显示的悬浮层。
            // 只有确认切到其他窗口或最小化后才隐藏。
            _foregroundLostSince = -1;
            ResetModeCandidate();
            return;
        }

        if (foreground != _gameHwnd)
        {
            // 某些输入法、系统 UI、驱动叠层会让前台 HWND 瞬间跳走几十到几百毫秒。
            // 给真正的 Alt+Tab 一个很短的确认期，同时保证游戏仍在前台时按钮不会闪退。
            ResetModeCandidate();
            if (_foregroundLostSince < 0) _foregroundLostSince = now;
            if (now - _foregroundLostSince < ForegroundLossGraceMilliseconds) return;
            HideForForegroundLoss();
            return;
        }
        _foregroundLostSince = -1;

        // 全屏切换/调整尺寸期间客户区可能短暂不可读；保留上一帧，不让虚拟键闪退。
        if (!TouchInputInjector.TryGetClientAreaOnScreen(_gameHwnd, out var left, out var top, out var right, out var bottom) ||
            right <= left || bottom <= top) return;

        // 原生客户区像素直接对齐，避免跨屏或 DPI 缩放时重复换算坐标；不覆盖游戏标题栏。
        // 只在显示、尺寸/位置变化或置顶状态丢失时调整，避免每 100ms 两次重排整个分层窗口。
        var bounds = (Left: left, Top: top, Width: right - left, Height: bottom - top);
        var showing = Visibility != Visibility.Visible;
        if (showing) Visibility = Visibility.Visible;
        if (showing || _lastClientBounds != bounds || (GetWindowLong(_overlayHwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0)
        {
            if (SetWindowPos(_overlayHwnd, HWND_TOPMOST, left, top, bounds.Width, bounds.Height, SWP_NOACTIVATE))
                _lastClientBounds = bounds;
        }
        if (_hidden || NativeMenuPassThrough) TouchMousePromotionFilter.Disable(_overlayHwnd);
        else TouchMousePromotionFilter.Enable(_gameHwnd, _overlayHwnd, OnPhysicalKeyDown);
        SyncInputMode();
    }

    private void HideForForegroundLoss()
    {
        if (Visibility != Visibility.Hidden)
        {
            ReleaseHeld();
            Visibility = Visibility.Hidden;
            _lastClientBounds = null;
        }
        TouchMousePromotionFilter.Disable(_overlayHwnd);
    }

    private void ResetModeCandidate()
    {
        _inputGeneration++;
        _inputMode.ResetCandidate();
        _modeChangeAllowedAfter = Compatibility.TickCount64 + ContactSettleMilliseconds;
    }

    private async void SyncInputMode()
    {
        var now = Compatibility.TickCount64;
        if (_closingDown || _hidden || !IsVisible || !IsGameForeground || HasActiveContact ||
            _cursorProbePending || now < _nextCursorProbeAt || now < _modeChangeAllowedAfter) return;

        var generation = _inputGeneration;
        _cursorProbePending = true;
        _nextCursorProbeAt = now + 100;
        try
        {
            var menu = await Task.Run(ReadGameCursorMode);
            // 探测期间开始过新手势、隐藏过窗口或切走过游戏的结果不能再用于清理输入。
            if (_closingDown || _hidden || !IsVisible || !IsGameForeground ||
                HasActiveContact || generation != _inputGeneration) return;
            now = Compatibility.TickCount64;
            if (!_inputMode.Observe(menu, now)) return;

            ReleaseHeld();
            ApplyOverlayVisibility();
        }
        catch { _inputMode.ResetCandidate(); }
        finally { _cursorProbePending = false; }
    }

    private void ApplyOverlayVisibility()
    {
        ViewPad.Visibility = _hidden || NativeMenuPassThrough ? Visibility.Collapsed : Visibility.Visible;
        // 菜单、加载和状态未确认期间不显示任何底部/世界控制键，Always 也不能绕过。
        ControlCanvas.Visibility = _hidden || IsMenuMode ? Visibility.Collapsed : Visibility.Visible;
        if (_overlayHwnd != IntPtr.Zero)
        {
            var style = GetWindowLong(_overlayHwnd, GWL_EXSTYLE);
            var next = NativeMenuPassThrough ? style | WS_EX_TRANSPARENT : style & ~WS_EX_TRANSPARENT;
            if (next != style) SetWindowLong(_overlayHwnd, GWL_EXSTYLE, next);
            if (NativeMenuPassThrough) TouchMousePromotionFilter.Disable(_overlayHwnd);
        }
        foreach (var key in _keys)
        {
            if (ReferenceEquals(key, RestoreKey) || key.Tag is not TouchControlDefinition c) continue;
            key.Visibility = c.Enabled && (c.Visibility == TouchControlVisibility.Always ||
                (c.Visibility == TouchControlVisibility.Menu) == IsMenuMode) ? Visibility.Visible : Visibility.Collapsed;
        }
        RestoreKey.Visibility = _hidden ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnControlsChanged()
    {
        if (_closingDown) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(OnControlsChanged)); return; }
        RebuildControls();
    }

    private void RebuildControls()
    {
        ReleaseHeld();
        ControlCanvas.Children.Clear();
        _keys.RemoveAll(k => !ReferenceEquals(k, RestoreKey));
        foreach (var control in TouchControlSettingsService.Load())
        {
            var key = new Border
            {
                Name = "Touch_" + System.Text.RegularExpressions.Regex.Replace(control.Id, "[^a-zA-Z0-9_]", "_"),
                Style = (Style)FindResource(control.Height <= 40 ? "SmallKeyStyle" : "PadKeyStyle"),
                Margin = new Thickness(0), Tag = control,
                CornerRadius = new CornerRadius(_preferences.CornerRadius),
                BorderThickness = new Thickness(_preferences.BorderWidth),
                Background = KeyBackground(),
                BorderBrush = new SolidColorBrush(Color.FromArgb(170, 140, 210, 200)),
                ToolTip = control.Mode == TouchControlMode.Command ? control.Label : control.Binding,
                Child = new TextBlock { Text = control.Label.Replace("\\n", "\n"), FontSize = _preferences.FontSize,
                    Style = (Style)FindResource(control.Height <= 40 ? "SmallKeyTextStyle" : "KeyTextStyle") }
            };
            ControlCanvas.Children.Add(key);
            HookKey(key);
        }
        PositionControls();
        ApplyOverlayVisibility();
    }

    private void PositionControls()
    {
        var width = ControlCanvas.ActualWidth;
        var height = ControlCanvas.ActualHeight;
        if (width <= 0 || height <= 0) return;
        foreach (var key in ControlCanvas.Children.OfType<Border>())
        {
            if (key.Tag is not TouchControlDefinition c) continue;
            key.Width = Math.Min(width, c.Width * _buttonScale);
            key.Height = Math.Min(height, c.Height * _buttonScale);
            var x = c.X * _buttonScale;
            var y = c.Y * _buttonScale;
            if (c.Anchor is TouchControlAnchor.TopRight or TouchControlAnchor.BottomRight) x = width - x - key.Width;
            else if (c.Anchor == TouchControlAnchor.BottomCenter) x += (width - key.Width) / 2;
            if (c.Anchor is TouchControlAnchor.BottomLeft or TouchControlAnchor.BottomRight or TouchControlAnchor.BottomCenter)
                y = height - y - key.Height;
            Canvas.SetLeft(key, Compatibility.Clamp(x, 0, Math.Max(0, width - key.Width)));
            Canvas.SetTop(key, Compatibility.Clamp(y, 0, Math.Max(0, height - key.Height)));
            Panel.SetZIndex(key, c.ZIndex);
        }
    }

    // ===================== 虚拟按键 =====================

    private void HookKey(Border key)
    {
        _keys.Add(key);
        key.TouchDown += Key_TouchDown;
        key.TouchUp += (_, e) => { e.Handled = true; ReleaseKeyTouch(e.TouchDevice.Id); };
        key.LostTouchCapture += (_, e) => ReleaseKeyTouch(e.TouchDevice.Id);
        key.MouseLeftButtonDown += Key_MouseDown;
        key.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (e.StylusDevice == null) ReleaseMouseKey();
        };
        key.LostMouseCapture += (_, _) => { if (ReferenceEquals(_mouseKey, key)) ReleaseMouseKey(); };
    }

    private bool KeyHasTouch(Border key) => _touchKeys.Values.Any(value => ReferenceEquals(value.Key, key));

    private void Key_TouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (_closingDown || !IsGameForeground || sender is not Border key || _touchKeys.ContainsKey(e.TouchDevice.Id)) return;
        ResetModeCandidate();
        var alreadyDown = KeyHasTouch(key) || ReferenceEquals(_mouseKey, key);
        _touchKeys[e.TouchDevice.Id] = (e.TouchDevice, key);
        if (!key.CaptureTouch(e.TouchDevice)) { _touchKeys.Remove(e.TouchDevice.Id); return; }
        if (!alreadyDown) OnKeyPressed(key, true);
    }

    private void ReleaseKeyTouch(int id)
    {
        if (!_touchKeys.Remove(id, out var touch)) return;
        ResetModeCandidate();
        if (ReferenceEquals(touch.Device.Captured, touch.Key)) touch.Key.ReleaseTouchCapture(touch.Device);
        if (!KeyHasTouch(touch.Key) && !ReferenceEquals(_mouseKey, touch.Key)) OnKeyPressed(touch.Key, false);
    }

    private void Key_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.StylusDevice != null || TouchInputInjector.IsInjectedMouseMessage ||
            _closingDown || !IsGameForeground || sender is not Border key) return;
        ReleaseMouseKey();
        ResetModeCandidate();
        _mouseKey = key;
        if (!key.CaptureMouse()) { _mouseKey = null; return; }
        if (!KeyHasTouch(key)) OnKeyPressed(key, true);
    }

    private void ReleaseMouseKey()
    {
        var key = _mouseKey;
        _mouseKey = null;
        if (key == null) return;
        ResetModeCandidate();
        if (key.IsMouseCaptured) key.ReleaseMouseCapture();
        if (!KeyHasTouch(key)) OnKeyPressed(key, false);
    }

    private void OnKeyPressed(Border sender, bool down)
    {
        if (_releasingHeld || (down && (_closingDown || !IsGameForeground))) return;
        if (sender.Tag is not TouchControlDefinition control) return;
        sender.Opacity = down ? 0.76 : 1.0;
        MotionService.Press(sender, down);
        var name = control.Binding.Trim().ToUpperInvariant();
        if (control.Mode == TouchControlMode.Command)
        {
            if (down) HandleUiCommand(name);
            return;
        }
        if (control.Mode == TouchControlMode.Tap)
        {
            if (!down) return;
            if (control.MenuAction != TouchMenuAction.None) ApplyMenuAction(control.MenuAction);
            if (name is "WHEEL_UP" or "WHEEL_DOWN") _backend.Wheel(name == "WHEEL_UP" ? 1 : -1);
            else { AcquireBinding(sender, name); ReleaseBinding(sender); }
            return;
        }
        if (control.Mode == TouchControlMode.Hold)
        {
            if (down) AcquireBinding(sender, name); else ReleaseBinding(sender);
            return;
        }
        if (!down) return;
        if (_activeBindings.ContainsKey(sender)) ReleaseBinding(sender); else AcquireBinding(sender, name);
        sender.Background = _activeBindings.ContainsKey(sender)
            ? new SolidColorBrush(Color.FromArgb(210, 20, 130, 110)) : KeyBackground();
        sender.Opacity = 1;
    }

    private void AcquireBinding(Border owner, string name)
    {
        if (_activeBindings.ContainsKey(owner)) return;
        TouchInputInjector.MouseButton? button = name switch
        {
            "MOUSE_L" => TouchInputInjector.MouseButton.Left, "MOUSE_R" => TouchInputInjector.MouseButton.Right,
            "MOUSE_M" => TouchInputInjector.MouseButton.Middle, _ => null
        };
        var keys = button.HasValue ? Array.Empty<ushort>() : name.Split('+').Select(part => part.Trim()).ToArray()
            .Select(TouchInputInjector.TryMapKey).Where(k => k.HasValue).Select(k => k!.Value).Distinct().ToArray();
        _activeBindings[owner] = (keys, button);
        foreach (var key in keys)
        {
            _keyReferences.TryGetValue(key, out var count); _keyReferences[key] = count + 1;
            if (count == 0) { _heldKeys.Add(key); TouchInputInjector.KeyDown(key); }
        }
        if (button is { } b)
        {
            _buttonReferences.TryGetValue(b, out var count); _buttonReferences[b] = count + 1;
            if (count == 0) { _heldButtons.Add(b); _backend.Button(b, true); }
        }
    }

    private void ReleaseBinding(Border owner)
    {
        if (!_activeBindings.Remove(owner, out var binding)) return;
        foreach (var key in Enumerable.Reverse(binding.Keys))
        {
            if (!_keyReferences.TryGetValue(key, out var count)) continue;
            if (count > 1) _keyReferences[key] = count - 1;
            else { _keyReferences.Remove(key); _heldKeys.Remove(key); TouchInputInjector.KeyUp(key); }
        }
        if (binding.Button is { } b && _buttonReferences.TryGetValue(b, out var references))
        {
            if (references > 1) _buttonReferences[b] = references - 1;
            else { _buttonReferences.Remove(b); _heldButtons.Remove(b); _backend.Button(b, false); }
        }
    }

    private void ApplyMenuAction(TouchMenuAction action)
    {
        ReleaseHeld();
        // 等待游戏处理刚注入的键；期间不发送绝对鼠标移动，以免变成视角跳转。
        var now = Compatibility.TickCount64;
        _menuTransitionUntil = now + GameInputModeTracker.MenuActionSettleMilliseconds;
        // 按键可能被忽略、重绑定或用于关闭子菜单。必须等游戏确认，不直接翻转显示状态。
        _inputMode.Request(action, now);
    }

    private void OnPhysicalKeyDown(ushort vk)
    {
        if (_closingDown || _settingsOpen || _hidden || !IsGameForeground) return;
        var control = _keys.Select(k => k.Tag).OfType<TouchControlDefinition>().FirstOrDefault(c => c.Enabled &&
            c.MenuAction != TouchMenuAction.None && c.Mode == TouchControlMode.Tap &&
            TouchInputInjector.MatchesKeyBinding(c.Binding, vk));
        if (control != null) ApplyMenuAction(control.MenuAction);
        else if (vk == 0x1B) ApplyMenuAction(TouchMenuAction.Toggle);
    }

    private void HandleUiCommand(string command)
    {
        switch (command)
        {
            case "SENS+": _sensitivity = Math.Min(10.0, _sensitivity + _preferences.SensitivityStep); break;
            case "SENS-": _sensitivity = Math.Max(0.05, _sensitivity - _preferences.SensitivityStep); break;
            case "GRAB": if (_gameHwnd != IntPtr.Zero) SetForegroundWindow(_gameHwnd); break;
            case "HIDE": SetHidden(!_hidden); break;
            case "SHOW": SetHidden(false); break;
            case "MENU":
                ReleaseHeld();
                _inputMode.ToggleManually(Compatibility.TickCount64);
                ApplyOverlayVisibility();
                break;
            case "KEYBOARD":
                ReleaseHeld();
                try { ScreenKeyboardService.Show(); }
                catch (Exception ex) { AppLog.Warn("屏幕键盘打开失败：" + ex.Message); }
                break;
            case "SETTINGS":
                // 离开当前触摸回调再显示可激活的设置窗口，防止遗留触摸捕获。
                ReleaseHeld();
                Dispatcher.BeginInvoke(new Action(OpenTouchSettings));
                break;
        }
    }

    private void OpenTouchSettings()
    {
        if (_settingsOpen || _closingDown) return;
        _settingsOpen = true;
        ReleaseHeld();
        TouchMousePromotionFilter.Disable(_overlayHwnd);
        Visibility = Visibility.Hidden;
        try { new TouchControlsSettingsWindow { Topmost = true }.ShowDialog(); }
        finally
        {
            _settingsOpen = false;
            _lastClientBounds = null;
            if (!_closingDown && IsWindow(_gameHwnd)) { SetForegroundWindow(_gameHwnd); FollowGameWindow(); }
        }
    }

    private void SetHidden(bool hidden)
    {
        ReleaseHeld();
        _hidden = hidden;
        SyncInputMode();
        ApplyOverlayVisibility();
        if (hidden || NativeMenuPassThrough || !IsGameForeground) TouchMousePromotionFilter.Disable(_overlayHwnd);
        else TouchMousePromotionFilter.Enable(_gameHwnd, _overlayHwnd, OnPhysicalKeyDown);
    }

    // ===================== 菜单指针 / 视角 =====================

    private void ViewPad_TouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (_hidden || _closingDown || !IsGameForeground || _viewTouch != null) return;
        if (Compatibility.TickCount64 < _menuTransitionUntil) return;
        // 关闭背包后的第一根手指可以立即恢复视角；单次落指样本绝不反向隐藏游戏按键。
        var game = _backend.ReadCapturedMode();
        if (_inputMode.ObserveAtContact(game, Compatibility.TickCount64))
        {
            ReleaseHeld();
            ApplyOverlayVisibility();
        }
        ResetModeCandidate();
        _viewTouch = e.TouchDevice;
        _viewDragStart = _viewDragLast = e.GetTouchPoint(ViewPad).Position;
        _viewDragTime = DateTime.UtcNow;
        _viewDragMoved = false;
        _viewDragIsMenu = IsMenuMode;
        _menuCarryDrag = false;
        _lookRemainderX = _lookRemainderY = 0;
        if (!ViewPad.CaptureTouch(e.TouchDevice)) { _viewTouch = null; return; }
        if (_viewDragIsMenu)
        {
            // 菜单/背包采用真正的“触点即指针”：落指只把光标放到手指下面，
            // 不立刻保持鼠标按下。普通点按因此不会再触发 GLFW/Windows 的鼠标捕获争抢。
            if (!MoveMenuPointer(_viewDragStart)) CancelViewGesture();
        }
    }

    private void ViewPad_LostTouchCapture(object? sender, TouchEventArgs e)
    {
        var touch = _viewTouch;
        if (touch == null || touch.Id != e.TouchDevice.Id) return;
        // 游戏收到按下后可能取得原生鼠标捕获。等这一轮输入处理结束，仍在屏幕上的
        // 同一个触点只恢复捕获，不补发按下，避免刚拿起物品就被提前松开。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!ReferenceEquals(_viewTouch, touch)) return;
            try
            {
                if (_hidden || _closingDown || !IsGameForeground || !ViewPad.IsVisible ||
                    touch.GetTouchPoint(ViewPad).Action == TouchAction.Up)
                {
                    CancelViewGesture();
                    return;
                }
                if (!ReferenceEquals(touch.Captured, ViewPad) && !ViewPad.CaptureTouch(touch))
                    CancelViewGesture();
            }
            catch (InvalidOperationException) { CancelViewGesture(); }
        }));
    }

    private bool ContinueViewGesture(TouchDevice device)
    {
        if (_viewTouch?.Id != device.Id) return false;
        if (_hidden || _closingDown || IsIconic(_gameHwnd)) { CancelViewGesture(); return false; }
        var foreground = GetForegroundWindow();
        if (foreground != _gameHwnd)
        {
            if (foreground != IntPtr.Zero) CancelViewGesture();
            return false;
        }
        // 一次手势沿用落指时确认的模式。触摸造成的光标隐藏或临时约束变化不应
        // 中途松开鼠标；显式按 ESC/E、切换窗口和关闭悬浮层仍会统一取消手势。
        return true;
    }

    private void ViewPad_TouchMove(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (!ContinueViewGesture(e.TouchDevice))
        {
            // 短暂没有前台窗口时丢弃这一帧位移，恢复后不积累成一次突然转向。
            if (_viewTouch?.Id == e.TouchDevice.Id) _viewDragLast = e.GetTouchPoint(ViewPad).Position;
            return;
        }
        var point = e.GetTouchPoint(ViewPad).Position;
        var moved = (point - _viewDragStart).Length >= (_viewDragIsMenu ? _preferences.MenuDragDistance : _preferences.TapDistance);
        if (_viewDragIsMenu && !_menuCarryDrag && moved &&
            (DateTime.UtcNow - _viewDragTime).TotalMilliseconds >= _preferences.MenuHoldMilliseconds)
        {
            // 普通菜单点按永不保持鼠标按下；只有明确“长按 + 拖动”才启用原生拖拽。
            // 从最初落指位置开始按下，再移动到当前触点，可继续操作滑块、滚动条和拖动物品。
            if (!MoveMenuPointer(_viewDragStart) || !PressMenuPointer())
            {
                CancelViewGesture();
                return;
            }
            _menuCarryDrag = true;
        }
        if (moved) _viewDragMoved = true;
        if (_viewDragIsMenu)
        {
            if (!MoveMenuPointer(point)) { CancelViewGesture(); return; }
        }
        else ApplyLook(ViewPad.PointToScreen(point) - ViewPad.PointToScreen(_viewDragLast));
        _viewDragLast = point;
    }

    private void ViewPad_TouchUp(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (!ContinueViewGesture(e.TouchDevice))
        {
            if (_viewTouch?.Id == e.TouchDevice.Id) CancelViewGesture();
            return;
        }
        var point = e.GetTouchPoint(ViewPad).Position;
        var menuGesture = _viewDragIsMenu;
        var tap = _preferences.TapToAttack && !menuGesture && !_viewDragMoved && (point - _viewDragStart).Length < _preferences.TapDistance &&
            (DateTime.UtcNow - _viewDragTime).TotalMilliseconds < _preferences.TapMilliseconds;
        if (_viewDragIsMenu)
        {
            if (!MoveMenuPointer(point)) { CancelViewGesture(); return; }
            if (_menuCarryDrag)
            {
                // 长按拖动：在手指当前位置正常松开鼠标。
                ReleaseMenuPointer();
            }
            else if (IsMenuPointerInsideGame())
            {
                // 普通点按：只在当前位置发送一次完整点击。背包格子与 ESC 菜单都是“点哪就是哪”。
                ClickMenuPointer();
            }
        }
        CancelViewGesture();
        if (menuGesture) RefreshInputModeAfterMenuInteraction();
        // 菜单不使用短按判定：停留、滑块拖动、下拉选择也必须有对应的按下/抬起。
        if (tap && !_heldButtons.Contains(TouchInputInjector.MouseButton.Left))
            _backend.Click(TouchInputInjector.MouseButton.Left);
    }

    private bool MoveMenuPointer(Point point)
    {
        var screen = ViewPad.PointToScreen(point);
        if (!TouchInputInjector.MenuPointerMove(_gameHwnd, (int)Math.Round(screen.X),
                (int)Math.Round(screen.Y), _menuPointerDown)) return false;
        _menuPointerScreen = screen;
        return true;
    }

    private bool PressMenuPointer()
    {
        if (_menuPointerDown) return true;
        _menuPointerDown = TouchInputInjector.MenuLeftButton(_gameHwnd,
            (int)Math.Round(_menuPointerScreen.X), (int)Math.Round(_menuPointerScreen.Y), true);
        return _menuPointerDown;
    }

    private bool ClickMenuPointer()
    {
        if (_menuPointerDown) return false;
        var x = (int)Math.Round(_menuPointerScreen.X);
        var y = (int)Math.Round(_menuPointerScreen.Y);
        if (!TouchInputInjector.MenuLeftButton(_gameHwnd, x, y, true)) return false;
        TouchInputInjector.MenuLeftButton(_gameHwnd, x, y, false);
        return true;
    }

    private void RefreshInputModeAfterMenuInteraction()
    {
        // “回到游戏 / 进入存档 / 进入服务器”会在一次菜单点击后立刻改变鼠标抓取状态。
        // 清掉打开菜单时的短暂模式锁，允许定时探测和下一次落指立即恢复相对视角。
        var now = Compatibility.TickCount64;
        _inputGeneration++;
        _inputMode.AfterMenuInteraction();
        _menuTransitionUntil = 0;
        _modeChangeAllowedAfter = now + 80;
        _nextCursorProbeAt = now + 80;
    }

    private void ReleaseMenuPointer()
    {
        if (!_menuPointerDown) return;
        _menuPointerDown = false;
        TouchInputInjector.MenuLeftButton(_gameHwnd,
            (int)Math.Round(_menuPointerScreen.X), (int)Math.Round(_menuPointerScreen.Y), false);
    }

    private bool IsMenuPointerInsideGame()
    {
        return TouchInputInjector.TryGetClientAreaOnScreen(_gameHwnd, out var left, out var top,
                   out var right, out var bottom) &&
               _menuPointerScreen.X >= left && _menuPointerScreen.X < right &&
               _menuPointerScreen.Y >= top && _menuPointerScreen.Y < bottom;
    }

    private void ApplyLook(Vector screenDelta)
    {
        // PointToScreen 已包含窗口 DPI 与按钮缩放，不能再乘一次 DPI。
        var fx = screenDelta.X * _sensitivity * _preferences.HorizontalMultiplier * (_preferences.InvertHorizontal ? -1 : 1) + _lookRemainderX;
        var fy = screenDelta.Y * _sensitivity * _preferences.VerticalMultiplier * (_preferences.InvertVertical ? -1 : 1) + _lookRemainderY;
        var dx = (int)Math.Truncate(fx);
        var dy = (int)Math.Truncate(fy);
        _lookRemainderX = fx - dx;
        _lookRemainderY = fy - dy;
        _backend.MoveLook(Compatibility.Clamp(dx, -250, 250), Compatibility.Clamp(dy, -250, 250));
    }

    private void CancelViewGesture()
    {
        var touch = _viewTouch;
        _viewTouch = null;
        if (touch != null) ResetModeCandidate();
        ReleaseMenuPointer();
        _menuCarryDrag = false;
        _lookRemainderX = _lookRemainderY = 0;
        if (touch != null && ReferenceEquals(touch.Captured, ViewPad)) ViewPad.ReleaseTouchCapture(touch);
    }

    // ===================== 收尾 =====================

    private void ReleaseHeld()
    {
        if (_releasingHeld) return;
        _releasingHeld = true;
        try
        {
            ResetModeCandidate();
            CancelViewGesture();
            TouchInputInjector.ReleaseAll(_heldKeys, Array.Empty<TouchInputInjector.MouseButton>());
            foreach (var button in _heldButtons.ToArray()) _backend.Button(button, false);
            _heldKeys.Clear(); _heldButtons.Clear();
            _keyReferences.Clear(); _buttonReferences.Clear(); _activeBindings.Clear();
            var touches = _touchKeys.Values.ToList();
            _touchKeys.Clear();
            foreach (var touch in touches)
                if (ReferenceEquals(touch.Device.Captured, touch.Key)) touch.Key.ReleaseTouchCapture(touch.Device);
            ReleaseMouseKey();
            foreach (var key in _keys)
            {
                key.Opacity = 1.0;
                MotionService.Reset(key);
                if (key.Tag is TouchControlDefinition { Mode: TouchControlMode.Toggle })
                    key.Background = KeyBackground();
            }
        }
        finally { _releasingHeld = false; }
    }

    private void Teardown()
    {
        if (_closingDown) return;
        _closingDown = true;
        _followTimer.Stop();
        TouchControlSettingsService.Changed -= OnControlsChanged;
        ReleaseHeld();
        TouchMousePromotionFilter.Disable(_overlayHwnd);
        _source?.RemoveHook(WindowProc);
        _source = null;
    }

    public void ShutdownOverlay()
    {
        Teardown();
        try { Close(); } catch { /* 已经关闭 */ }
    }
}
