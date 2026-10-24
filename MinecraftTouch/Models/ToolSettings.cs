namespace MinecraftTouch.Models;

public sealed class ToolSettings
{
    public GameInputBackendKind InputBackend { get; set; } = GameInputBackendKind.Auto;
    public int SettingsRevision { get; set; } = 1;
    public TouchpadPreferences Touchpad { get; set; } = new();
    public List<InstanceRule> InstanceRules { get; set; } = new();
    public bool NotificationsEnabled { get; set; } = true;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool AnimationsEnabled { get; set; } = true;
    public ToolSettings Copy()
    {
        var copy = (ToolSettings)MemberwiseClone();
        copy.Touchpad = Touchpad.Copy();
        copy.InstanceRules = InstanceRules.Select(r => r.Copy()).ToList();
        return copy;
    }
    public int TouchLayoutRevision { get; set; }
    public bool DarkMode { get; set; } = true;
    public double TouchOverlayButtonScale { get; set; } = 1.0;
    public double TouchOverlayOpacityPercent { get; set; } = 85;
    public double TouchOverlayLookSensitivity { get; set; } = 1.4;
    public int SuccessfulStarts { get; set; }
    public double ActiveSeconds { get; set; }
    public bool RecommendationDismissed { get; set; }
    public long RecommendationSnoozedUntilUtcTicks { get; set; }
    public bool ShouldRecommend(DateTime utcNow) => !RecommendationDismissed &&
        utcNow.Ticks >= RecommendationSnoozedUntilUtcTicks &&
        (SuccessfulStarts >= 5 || ActiveSeconds >= 7200);
}
