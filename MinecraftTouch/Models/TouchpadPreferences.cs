namespace MinecraftTouch.Models;

public sealed class TouchpadPreferences
{
    public double HorizontalMultiplier { get; set; } = 1;
    public double VerticalMultiplier { get; set; } = 1;
    public bool InvertHorizontal { get; set; }
    public bool InvertVertical { get; set; }
    public bool TapToAttack { get; set; } = true;
    public double TapDistance { get; set; } = 12;
    public double TapMilliseconds { get; set; } = 300;
    public double MenuDragDistance { get; set; } = 12;
    public double MenuHoldMilliseconds { get; set; } = 350;
    public double CornerRadius { get; set; } = 14;
    public double FontSize { get; set; } = 14;
    public double BorderWidth { get; set; } = 1;
    public double KeyFillOpacity { get; set; } = 55;
    public double SensitivityStep { get; set; } = 0.05;
    public TouchpadPreferences Copy() => (TouchpadPreferences)MemberwiseClone();
    public void Normalize()
    {
        double N(double v, double min, double max, double fallback) => Services.Compatibility.IsFinite(v) && v >= min && v <= max ? v : fallback;
        HorizontalMultiplier = N(HorizontalMultiplier, .05, 5, 1);
        VerticalMultiplier = N(VerticalMultiplier, .05, 5, 1);
        TapDistance = N(TapDistance, 1, 60, 12);
        TapMilliseconds = N(TapMilliseconds, 50, 1000, 300);
        MenuDragDistance = N(MenuDragDistance, 1, 60, 12);
        MenuHoldMilliseconds = N(MenuHoldMilliseconds, 100, 1500, 350);
        CornerRadius = N(CornerRadius, 0, 50, 14);
        FontSize = N(FontSize, 8, 32, 14);
        BorderWidth = N(BorderWidth, 0, 5, 1);
        KeyFillOpacity = N(KeyFillOpacity, 5, 100, 55);
        SensitivityStep = N(SensitivityStep, .01, 1, .05);
    }
}

public enum StartupBehavior { Disabled, Ask, Automatic }
public sealed class InstanceRule
{
    public string ProcessName { get; set; } = "javaw";
    public string WindowTitle { get; set; } = "";
    public bool ExactTitle { get; set; } = true;
    public StartupBehavior Behavior { get; set; } = StartupBehavior.Ask;
    public string Display => $"{ProcessName} · {WindowTitle} · {(ExactTitle ? "标题完全匹配" : "标题包含")} · {(Behavior == StartupBehavior.Automatic ? "自动开启" : Behavior == StartupBehavior.Ask ? "询问后开启" : "已停用")}";
    public bool Matches(string process, string title) =>
        Behavior != StartupBehavior.Disabled && !string.IsNullOrWhiteSpace(ProcessName) && !string.IsNullOrWhiteSpace(WindowTitle) &&
        string.Equals(ProcessName, process, StringComparison.OrdinalIgnoreCase) &&
        (ExactTitle ? string.Equals(WindowTitle, title, StringComparison.OrdinalIgnoreCase) : title.IndexOf(WindowTitle, StringComparison.OrdinalIgnoreCase) >= 0);
    public InstanceRule Copy() => (InstanceRule)MemberwiseClone();
}
