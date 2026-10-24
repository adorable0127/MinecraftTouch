namespace MinecraftTouch.Services;

/// <summary>把原生光标证据转换为菜单/游戏/未知；未知不能让游戏按键消失。</summary>
internal static class GameCursorClassifier
{
    // 单色光标的上半幅是 AND 掩码、下半幅是 XOR 掩码。
    // GLFW 在部分版本/远程桌面中用透明光标代替 NULL，非零句柄也可能代表游戏视角。
    public static bool? IsBlankMonochrome(int width, int height, Func<int, int, bool> whitePixel)
    {
        if (width <= 0 || height <= 0 || height % 2 != 0 || width > 256 || height > 512) return null;
        var cursorHeight = height / 2;
        for (var y = 0; y < cursorHeight; y++)
            for (var x = 0; x < width; x++)
                if (!whitePixel(x, y) || whitePixel(x, y + cursorHeight)) return false;
        return true;
    }

    public static bool? Classify(bool confined, bool wholeDesktop, bool? cursorImageBlank,
        bool cursorShowing, bool cursorSuppressed, bool refreshedByGame)
    {
        // 明确的客户区约束优先于 Windows 暂时显示/抑制的系统箭头。
        // 单屏全屏时约束恰好等于桌面，须同时确认游戏使用的是空光标。
        if (confined && (!wholeDesktop || cursorImageBlank == true)) return false;

        // 只有游戏自己确认的非空光标 + 已释放约束才足以隐藏游戏态按键。
        // 触摸抑制时仍可确认菜单，但不能使用残留的全局箭头句柄。
        if (refreshedByGame && cursorImageBlank == false && (cursorShowing || cursorSuppressed) &&
            (!confined || wholeDesktop)) return true;

        return null;
    }
}
