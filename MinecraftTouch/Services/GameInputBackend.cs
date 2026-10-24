using System.Runtime.InteropServices;
using System.Text;
using MinecraftTouch.Models;

namespace MinecraftTouch.Services;

/// <summary>按 HWND 识别，不根据可能被启动器改写的标题或游戏版本猜测后端。</summary>
internal static class GameBackendDetection
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int count);

    public static string WindowClass(IntPtr hwnd)
    {
        var text = new StringBuilder(256);
        return GetClassName(hwnd, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    public static GameInputBackendKind Detect(string windowClass)
    {
        if (windowClass.StartsWith("GLFW", StringComparison.OrdinalIgnoreCase))
            return GameInputBackendKind.Glfw;
        if (windowClass.StartsWith("SDL", StringComparison.OrdinalIgnoreCase))
            return GameInputBackendKind.Sdl;
        return GameInputBackendKind.Auto;
    }
}

/// <summary>每个悬浮层拥有自己的后端；持有鼠标状态绝不跨游戏实例共享。</summary>
internal class GameInputBackend
{
    protected readonly IntPtr Game;
    protected bool IsForeground => GameWindowDiscovery.GetForegroundWindow() == Game;
    public virtual string Name => "SDL / 通用系统输入（原始上传版）";
    public virtual bool NativeMenuTouch => true;
    protected GameInputBackend(IntPtr game) => Game = game;

    public static GameInputBackend Create(IntPtr game, GameInputBackendKind preference)
    {
        var windowClass = GameBackendDetection.WindowClass(game);
        var kind = preference == GameInputBackendKind.Auto ? GameBackendDetection.Detect(windowClass) : preference;
        GameInputBackend backend = kind == GameInputBackendKind.Glfw
            ? new GlfwInputBackend(game) : new GameInputBackend(game);
        AppLog.Write($"[输入后端] HWND={game}, Class={windowClass}, 选择={preference}, 执行={backend.Name}");
        return backend;
    }

    public virtual void MoveLook(int dx, int dy)
    {
        if (IsForeground) TouchInputInjector.MouseMoveRelative(dx, dy);
    }
    public virtual void Button(TouchInputInjector.MouseButton button, bool down)
    {
        if (down && !IsForeground) return;
        if (down) TouchInputInjector.MouseDown(button); else TouchInputInjector.MouseUp(button);
    }
    public void Click(TouchInputInjector.MouseButton button) { Button(button, true); Button(button, false); }
    public virtual void Wheel(int notches)
    {
        if (IsForeground) TouchInputInjector.MouseWheel(notches);
    }
    public virtual bool? ReadMenuMode() => TouchInputInjector.ReadGameMenuMode(Game);
    public virtual bool? ReadCapturedMode() => TouchInputInjector.ReadCapturedGameMode(Game);
}

/// <summary>
/// GLFW 独立执行路径：按钮/滚轮定向投递；视角将手指增量叠加到当前系统光标位置，
/// 由现有消息入口转交真实窗口坐标，让 GLFW 计算增量、回中。
/// 绝不把手指屏幕落点用作视角目标，也不同时叠加另一份相对输入。
/// Raw Input 不接受合成位移的环境须在游戏内关闭原始鼠标输入。
/// </summary>
internal sealed class GlfwInputBackend : GameInputBackend
{
    private readonly HashSet<TouchInputInjector.MouseButton> _buttons = new();
    public override string Name => "GLFW 光标增量兼容输入（建议关闭游戏 Raw Input）";
    public override bool NativeMenuTouch => false;
    private bool _lookFailureLogged;
    public GlfwInputBackend(IntPtr game) : base(game) { }
    private int ButtonFlags => (_buttons.Contains(TouchInputInjector.MouseButton.Left) ? 1 : 0) |
        (_buttons.Contains(TouchInputInjector.MouseButton.Right) ? 2 : 0) |
        (_buttons.Contains(TouchInputInjector.MouseButton.Middle) ? 16 : 0);

    public override void MoveLook(int dx, int dy)
    {
        if (!IsForeground) return;
        if (TouchInputInjector.GlfwMoveCursorDelta(Game, dx, dy)) _lookFailureLogged = false;
        else if (!_lookFailureLogged)
        {
            _lookFailureLogged = true;
            AppLog.Write("[GLFW] 光标增量发送失败；检查游戏前台状态及工具/游戏权限。");
        }
    }

    public override void Button(TouchInputInjector.MouseButton button, bool down)
    {
        if (down && !IsForeground) return;
        if (down ? !_buttons.Add(button) : !_buttons.Remove(button)) return;
        uint message = button switch
        {
            TouchInputInjector.MouseButton.Left => down ? 0x0201u : 0x0202u,
            TouchInputInjector.MouseButton.Right => down ? 0x0204u : 0x0205u,
            _ => down ? 0x0207u : 0x0208u
        };
        if (!TouchInputInjector.PostGlfwMouseMessage(Game, message, ButtonFlags))
        {
            if (down) _buttons.Remove(button);
            AppLog.Write("[GLFW] 鼠标按钮投递失败；请确认游戏与工具权限级别一致。");
        }
    }

    public override void Wheel(int notches)
    {
        if (IsForeground && !TouchInputInjector.PostGlfwMouseMessage(Game, 0x020A, ButtonFlags, notches))
            AppLog.Write("[GLFW] 滚轮投递失败。");
    }

    public override bool? ReadMenuMode() => TouchInputInjector.ReadGameMenuMode(Game, glfw: true);
}
