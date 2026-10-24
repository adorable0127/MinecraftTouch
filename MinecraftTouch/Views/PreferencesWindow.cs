using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MinecraftTouch.Models;
using MinecraftTouch.Services;

namespace MinecraftTouch.Views;

public sealed class PreferencesWindow : Window
{
    private readonly ToolSettings _draft = SettingsStore.Current.Copy();
    private readonly List<NumericSetting> _numbers = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10) };
    private readonly ListBox _ruleList = new() { MinHeight = 120, MaxHeight = 220, DisplayMemberPath = "Display" };
    private readonly TextBox _process = new() { Text = "javaw", Padding = new Thickness(10) };
    private readonly TextBox _title = new() { Padding = new Thickness(10) };
    private readonly CheckBox _exact = new() { Content = "窗口标题完全匹配（关闭后使用包含匹配）", IsChecked = true, Margin = new Thickness(0, 10, 0, 10) };
    private readonly ComboBox _behavior = new() { ItemsSource = new[] { "停用规则", "每次询问后开启", "自动开启触屏模式" }, SelectedIndex = 1 };
    public PreferencesWindow(GameProcessInfo? selected = null)
    {
        Title = $"设置 · MinecraftTouch {App.Version}";
        SetResourceReference(IconProperty, "ToolIcon");
        Width = Math.Min(880, SystemParameters.WorkArea.Width); Height = Math.Min(800, SystemParameters.WorkArea.Height);
        MinWidth = 650; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(26) }; Content = root;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        header.Children.Add(new TextBlock { Text = "按你的习惯，精确调整。", FontSize = 26, FontWeight = FontWeights.SemiBold });
        header.Children.Add(Muted("触摸板 · 实例联动 · 通知与外观", new Thickness(0, 8, 0, 0)));
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(8, 0, 8, 0) };
        cancel.Click += (_, _) => Close(); buttons.Children.Add(cancel);
        var save = new Button { Content = "保存并应用", Style = (Style)FindResource("PrimaryButton") };
        save.Click += (_, _) => Save(); buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Right); footer.Children.Add(buttons); footer.Children.Add(_status);
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var tabs = new TabControl(); root.Children.Add(tabs);
        var pad = AddTab(tabs, "触摸板精调");
        Section(pad, "外观与尺寸", "滑块、± 按钮和数值输入均可使用。数值输入支持两位小数；保存后立即应用。");
        var previewText = new TextBlock { Text = "跳跃  ␣", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var preview = new Border { Width = 128, Height = 64, Child = previewText, BorderBrush = new SolidColorBrush(Color.FromRgb(122, 213, 190)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 14) };
        pad.Children.Add(preview);
        void Preview()
        {
            preview.CornerRadius = new CornerRadius(_draft.Touchpad.CornerRadius);
            preview.BorderThickness = new Thickness(_draft.Touchpad.BorderWidth);
            previewText.FontSize = _draft.Touchpad.FontSize;
            preview.Background = new SolidColorBrush(Color.FromArgb((byte)(_draft.Touchpad.KeyFillOpacity * 2.55), 18, 30, 44));
            preview.Opacity = _draft.TouchOverlayOpacityPercent / 100;
            preview.Width = 128 * _draft.TouchOverlayButtonScale; preview.Height = 64 * _draft.TouchOverlayButtonScale;
        }
        Number(pad, "按键整体缩放", "倍", .25, 3, .01, _draft.TouchOverlayButtonScale, v => { _draft.TouchOverlayButtonScale = v; Preview(); });
        Number(pad, "整体不透明度", "%", 20, 100, 1, _draft.TouchOverlayOpacityPercent, v => { _draft.TouchOverlayOpacityPercent = v; Preview(); });
        Number(pad, "按键底色不透明度", "%", 5, 100, 1, _draft.Touchpad.KeyFillOpacity, v => { _draft.Touchpad.KeyFillOpacity = v; Preview(); });
        Number(pad, "按键圆角", "DIP", 0, 50, .5, _draft.Touchpad.CornerRadius, v => { _draft.Touchpad.CornerRadius = v; Preview(); });
        Number(pad, "边框粗细", "DIP", 0, 5, .1, _draft.Touchpad.BorderWidth, v => { _draft.Touchpad.BorderWidth = v; Preview(); });
        Number(pad, "按键字号", "DIP", 8, 32, .5, _draft.Touchpad.FontSize, v => { _draft.Touchpad.FontSize = v; Preview(); });
        Preview();
        Section(pad, "视角控制", "总灵敏度 × 横轴 / 纵轴倍率。保留亚像素位移，低灵敏度下也能细调视角。");
        Number(pad, "总灵敏度", "倍", .05, 10, .01, _draft.TouchOverlayLookSensitivity, v => _draft.TouchOverlayLookSensitivity = v);
        Number(pad, "横轴倍率", "倍", .05, 5, .01, _draft.Touchpad.HorizontalMultiplier, v => _draft.Touchpad.HorizontalMultiplier = v);
        Number(pad, "纵轴倍率", "倍", .05, 5, .01, _draft.Touchpad.VerticalMultiplier, v => _draft.Touchpad.VerticalMultiplier = v);
        Number(pad, "屏上灵敏度 ± 步进", "倍", .01, 1, .01, _draft.Touchpad.SensitivityStep, v => _draft.Touchpad.SensitivityStep = v);
        Toggle(pad, "反转横轴", _draft.Touchpad.InvertHorizontal, v => _draft.Touchpad.InvertHorizontal = v);
        Toggle(pad, "反转纵轴", _draft.Touchpad.InvertVertical, v => _draft.Touchpad.InvertVertical = v);
        Section(pad, "轻触与背包手势", "轻触攻击仅在游戏视角模式生效；菜单操作保持原生指针行为。距离单位为 DIP。");
        Toggle(pad, "轻触空白区域攻击", _draft.Touchpad.TapToAttack, v => _draft.Touchpad.TapToAttack = v);
        Number(pad, "轻触最大位移", "DIP", 1, 60, .5, _draft.Touchpad.TapDistance, v => _draft.Touchpad.TapDistance = v);
        Number(pad, "轻触最长时间", "毫秒", 50, 1000, 10, _draft.Touchpad.TapMilliseconds, v => _draft.Touchpad.TapMilliseconds = v);
        Number(pad, "菜单拖动判定距离", "DIP", 1, 60, .5, _draft.Touchpad.MenuDragDistance, v => _draft.Touchpad.MenuDragDistance = v);
        Number(pad, "背包长按拾取时间", "毫秒", 100, 1500, 10, _draft.Touchpad.MenuHoldMilliseconds, v => _draft.Touchpad.MenuHoldMilliseconds = v);
        var reset = new Button { Content = "恢复触摸板默认值", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 8) };
        reset.Click += (_, _) =>
        {
            // Keep other pending settings; all numeric controls have matching default order.
            var values = new double[] { 1, 85, 55, 14, 1, 14, 1.4, 1, 1, .05, 12, 300, 12, 350 };
            for (var i = 0; i < values.Length; i++) _numbers[i].SetValue(values[i]);
            foreach (var check in pad.Children.OfType<CheckBox>()) check.IsChecked = check.Content.ToString() == "轻触空白区域攻击";
            _status.Text = "默认参数已载入，保存后生效。";
        };
        pad.Children.Add(reset);
        var compatibility = AddTab(tabs, "游戏兼容性");
        Section(compatibility, "游戏输入后端", "自动模式根据实际窗口类名识别 GLFW / SDL，不依赖游戏版本号。自定义窗口类名可手动选择；保存后应用到所有已开启的触摸板。");
        var backend = new ComboBox
        {
            ItemsSource = new[] { "自动识别（推荐）", "GLFW 兼容输入", "SDL / 原始上传版输入" },
            SelectedIndex = (int)_draft.InputBackend,
            Margin = new Thickness(0, 8, 0, 16)
        };
        backend.SelectionChanged += (_, _) =>
        {
            if (backend.SelectedIndex >= 0) _draft.InputBackend = (GameInputBackendKind)backend.SelectedIndex;
        };
        compatibility.Children.Add(backend);
        compatibility.Children.Add(Muted("旧版游戏：如果按键有效但拖动不能转动视角，请在游戏的鼠标设置里关闭“原始鼠标输入 / Raw Input”，然后重新进入游戏画面。此工具不会自动修改游戏配置。GLFW 路径使用当前光标加手指增量及窗口消息，不模拟硬件 Raw Input。SDL 路径保留原始上传版的相对视角输入。", new Thickness(0)));
        var rules = AddTab(tabs, "实例启动联动");
        Section(rules, "让触屏模式跟随实例", "工具运行期间，每 2 秒发现新窗口。相同进程名和标题的实例共享规则；每个进程只询问一次。启动工具时已存在的匹配窗口也会检查。规则按列表顺序匹配，首条生效。");
        rules.Children.Add(_ruleList); RefreshRules();
        var delete = new Button { Content = "删除选中规则", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 14) };
        delete.Click += (_, _) => { if (_ruleList.SelectedItem is InstanceRule r) { _draft.InstanceRules.Remove(r); RefreshRules(); } }; rules.Children.Add(delete);
        rules.Children.Add(Muted("进程名（不含 .exe）", new Thickness(0, 8, 0, 6))); rules.Children.Add(_process);
        rules.Children.Add(Muted("实例窗口标题", new Thickness(0, 12, 0, 6))); rules.Children.Add(_title);
        rules.Children.Add(_exact); rules.Children.Add(_behavior);
        if (selected != null) { _process.Text = selected.ProcessName; _title.Text = selected.VersionId; }
        _ruleList.SelectionChanged += (_, _) =>
        {
            if (_ruleList.SelectedItem is not InstanceRule r) return;
            _process.Text = r.ProcessName; _title.Text = r.WindowTitle; _exact.IsChecked = r.ExactTitle; _behavior.SelectedIndex = (int)r.Behavior;
        };
        var ruleButtons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) }; rules.Children.Add(ruleButtons);
        foreach (var edit in new[] { false, true })
        {
            var b = new Button { Content = edit ? "更新选中规则" : "添加规则", Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) =>
            {
                var process = _process.Text.Trim(); if (process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) process = process.Substring(0, process.Length - 4);
                if (process.Length == 0 || _title.Text.Trim().Length == 0 || process.IndexOfAny(new[] { '/', '\\', '*', '?' }) >= 0)
                { _status.Text = "请输入有效进程名和非空窗口标题。"; return; }
                if (edit && _ruleList.SelectedItem is not InstanceRule) { _status.Text = "请先选中要更新的规则。"; return; }
                var rule = edit ? (InstanceRule)_ruleList.SelectedItem : new InstanceRule();
                rule.ProcessName = process; rule.WindowTitle = _title.Text.Trim(); rule.ExactTitle = _exact.IsChecked == true; rule.Behavior = (StartupBehavior)_behavior.SelectedIndex;
                if (!edit) _draft.InstanceRules.Add(rule); RefreshRules(); _status.Text = "规则已编辑，保存后生效。";
            }; ruleButtons.Children.Add(b);
        }
        var general = AddTab(tabs, "通知与外观");
        Section(general, "保持舒适，减少打扰", "通知使用 Windows 系统托盘气泡；系统勿扰设置可能阻止显示。批准提示不受通知开关影响。");
        Toggle(general, "启用系统通知（开启、关闭、失败与新版本）", _draft.NotificationsEnabled, v => _draft.NotificationsEnabled = v);
        Toggle(general, "启动工具时检查正式版更新", _draft.CheckUpdatesOnStartup, v => _draft.CheckUpdatesOnStartup = v);
        Toggle(general, "启用界面与触屏按键动画", _draft.AnimationsEnabled, v => _draft.AnimationsEnabled = v);
        general.Children.Add(Muted("更新来源：adorable0127 / MinecraftTouch\n检查只获取正式版信息；点击发布页后自行下载更新。", new Thickness(0, 22, 0, 0)));
        Loaded += (_, _) => MotionService.Enter(root);
    }
    private void RefreshRules() { _ruleList.ItemsSource = null; _ruleList.ItemsSource = _draft.InstanceRules; }
    private static TextBlock Muted(string text, Thickness margin)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin, LineHeight = 22 };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush"); return block;
    }
    private static StackPanel AddTab(TabControl tabs, string label)
    {
        var panel = new StackPanel { Margin = new Thickness(8, 10, 16, 16) };
        tabs.Items.Add(new TabItem { Header = label, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } }); return panel;
    }
    private static void Section(Panel panel, string title, string detail)
    {
        panel.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
        panel.Children.Add(Muted(detail, new Thickness(0, 0, 0, 16)));
    }
    private void Number(Panel panel, string title, string unit, double min, double max, double step, double value, Action<double> set)
    {
        var n = new NumericSetting(title, unit, min, max, step, value); n.Changed += () => set(n.Value); _numbers.Add(n); panel.Children.Add(n);
    }
    private static void Toggle(Panel panel, string text, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 10, 0, 10) };
        c.Checked += (_, _) => set(true); c.Unchecked += (_, _) => set(false); panel.Children.Add(c);
    }
    private void Save()
    {
        var invalid = _numbers.FirstOrDefault(n => !n.IsValid);
        if (invalid != null) { _status.Text = "请修正数值：" + invalid.Label; return; }
        // Usage counters may change while the modal window is open.
        _draft.ActiveSeconds = SettingsStore.Current.ActiveSeconds; _draft.SuccessfulStarts = SettingsStore.Current.SuccessfulStarts;
        if (!SettingsStore.TryApply(_draft)) { _status.Text = "保存失败：" + SettingsStore.LastSaveError; return; }
        TouchOverlayService.ApplySettings(_draft);
        DialogResult = true;
    }
}
