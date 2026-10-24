using Forms = System.Windows.Forms;

namespace MinecraftTouch.Services;
internal sealed class NotificationService : IDisposable
{
    private Forms.NotifyIcon? _icon;
    public void Show(string title, string message, bool error = false)
    {
        if (!SettingsStore.Current.NotificationsEnabled) return;
        try
        {
            _icon ??= new Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location)
                    ?? System.Drawing.SystemIcons.Information,
                Text = "MinecraftTouch", Visible = true
            };
            _icon.ShowBalloonTip(4500, title, message, error ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        }
        catch (Exception ex) { AppLog.Write("系统通知不可用：" + ex.Message); }
    }
    public void ApplyPreference() { if (!SettingsStore.Current.NotificationsEnabled) Dispose(); }
    public void Dispose() { if (_icon == null) return; _icon.Visible = false; _icon.Dispose(); _icon = null; }
}
