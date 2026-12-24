using MinecraftTouch.Services;

namespace MinecraftTouch.Views;

internal static class TouchOverlayCleanup
{
    // A lost device or a destroyed HWND can fail one cleanup step. Always release the other resources.
    internal static void Run(Action release)
    {
        try { release(); }
        catch (Exception ex) { AppLog.Write("释放触屏会话资源：" + ex); }
    }
}
