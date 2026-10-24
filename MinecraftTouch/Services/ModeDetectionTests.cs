using MinecraftTouch.Models;

namespace MinecraftTouch.Services;

/// <summary>不依赖 WPF/Win32 的回归检查，同时供 --self-test 和独立测试入口使用。</summary>
internal static class ModeDetectionTests
{
    public static void Run(Action<bool, string> check)
    {
        check(GameCursorClassifier.Classify(true, true, true, false, false, true) == false,
            "single-monitor fullscreen capture is gameplay without a previously observed menu");
        check(GameCursorClassifier.Classify(true, true, true, true, true, true) == false,
            "transparent GLFW cursor with a nonzero handle is still fullscreen gameplay");
        check(GameCursorClassifier.Classify(true, false, false, true, false, false) == false,
            "windowed capture wins over a transient system arrow");
        check(GameCursorClassifier.Classify(true, true, false, true, false, false) == null,
            "stale fullscreen desktop arrow cannot hide game controls");
        check(GameCursorClassifier.Classify(false, true, false, false, true, false) == null,
            "touch-suppressed residual cursor is not a menu sample");
        check(GameCursorClassifier.Classify(false, false, false, false, true, false) == null,
            "suppressed residual cursor outside a window is still unknown");
        check(GameCursorClassifier.Classify(false, true, false, true, false, true) == true,
            "game-confirmed visible cursor and released capture identify a menu");
        check(GameCursorClassifier.Classify(true, true, false, false, true, true) == true,
            "game-confirmed fullscreen menu works with touch cursor suppression");
        check(GameCursorClassifier.Classify(false, true, true, false, false, true) == null,
            "hidden loading cursor without capture is unknown");
        check(GameCursorClassifier.Classify(true, true, null, true, false, true) == null,
            "cursor image inspection failure cannot become a fullscreen menu");
        check(GameCursorClassifier.IsBlankMonochrome(2, 4, (x, y) => y < 2) == true,
            "transparent monochrome cursor AND/XOR masks");
        check(GameCursorClassifier.IsBlankMonochrome(2, 4, (x, y) => y < 2 || (x == 0 && y == 2)) == false,
            "visible XOR cursor pixel is not transparent");
        check(GameCursorClassifier.IsBlankMonochrome(2, 4, (x, y) => y < 2 && !(x == 0 && y == 0)) == false,
            "opaque AND cursor pixel is not transparent");
        check(GameCursorClassifier.IsBlankMonochrome(2, 3, (x, y) => true) == null,
            "malformed cursor mask remains unknown");

        var mode = new GameInputModeTracker();
        check(!mode.IsMenu, "game controls visible at startup");
        check(!mode.Observe(null, 0) && !mode.Observe(null, 5000) && !mode.IsMenu,
            "unknown observations preserve gameplay controls");
        check(!mode.ObserveAtContact(true, 5100) && !mode.IsMenu,
            "one touchdown menu sample cannot hide controls");

        mode = new GameInputModeTracker();
        for (var time = 0; time < 500; time += 100)
            check(!mode.Observe(true, time) && !mode.IsMenu, "menu confirmation pending at " + time);
        check(mode.Observe(true, 500) && mode.IsMenu, "continuous confirmed menu observations hide game-only controls");
        check(!mode.Observe(null, 600) && mode.IsMenu, "unknown observations preserve a confirmed menu");
        check(mode.ObserveAtContact(false, 700) && !mode.IsMenu,
            "first touch after recapture immediately restores gameplay");

        mode = new GameInputModeTracker();
        mode.Observe(true, 0); mode.Observe(true, 100); mode.Observe(null, 200);
        mode.Observe(true, 300); mode.Observe(true, 400); mode.Observe(true, 500);
        check(!mode.Observe(true, 600) && !mode.IsMenu, "unknown sample breaks automatic menu confirmation");
        mode.Observe(true, 700);
        check(mode.Observe(true, 800) && mode.IsMenu, "menu confirmation restarts after an unknown sample");

        mode = new GameInputModeTracker();
        mode.Observe(true, 0); mode.Observe(true, 100);
        check(!mode.Observe(true, 1000) && !mode.IsMenu, "a long probe gap cannot count as continuous menu evidence");
        mode.Observe(true, 1100); mode.Observe(true, 1200); mode.Observe(true, 1300); mode.Observe(true, 1400);
        check(mode.Observe(true, 1500) && mode.IsMenu, "confirmation works after a delayed probe restarts");

        mode = new GameInputModeTracker();
        mode.Observe(true, 0); mode.Observe(true, 100); mode.Observe(true, 200);
        mode.ResetCandidate(); mode.Observe(true, 300); mode.Observe(true, 400);
        check(!mode.Observe(true, 500) && !mode.IsMenu, "touch/focus invalidation cancels pending menu confirmation");

        mode = new GameInputModeTracker();
        mode.Request(TouchMenuAction.Open, 0);
        check(!mode.IsMenu, "ignored or rebound E key cannot immediately hide gameplay controls");
        check(!mode.Observe(false, 200) && !mode.IsMenu, "ignored menu key keeps confirmed gameplay visible");
        check(!mode.Observe(null, 2000) && !mode.IsMenu, "expired menu request cannot hide controls on unknown evidence");

        mode = new GameInputModeTracker();
        mode.Request(TouchMenuAction.Open, 0);
        check(!mode.Observe(true, 150) && !mode.IsMenu, "wait for game to process an opening menu key");
        check(!mode.Observe(true, 200) && !mode.IsMenu, "even a requested menu cannot hide controls on one sample");
        check(mode.Observe(true, 300) && mode.IsMenu, "confirmed E/ESC/T menu opens promptly after settling");
        mode.Request(TouchMenuAction.Toggle, 350);
        check(!mode.Observe(true, 550) && mode.IsMenu, "ESC closing a submenu does not show gameplay controls");
        check(mode.Observe(false, 600) && !mode.IsMenu, "actual recapture restores controls without a second sample");

        mode.Request(TouchMenuAction.Open, 700);
        mode.Observe(true, 900); mode.Observe(true, 1000);
        mode.Request(TouchMenuAction.Toggle, 1050);
        check(!mode.Observe(true, 1300) && mode.IsMenu, "typing E in an open chat cannot flip menu visibility");
        mode.AfterMenuInteraction();
        check(mode.ObserveAtContact(false, 1350) && !mode.IsMenu,
            "Return to Game menu click clears stale request locks");

        mode = new GameInputModeTracker();
        mode.Request(TouchMenuAction.Open, 0);
        check(!mode.Observe(true, 1600) && !mode.IsMenu, "expired open request does not fast-confirm a later menu");

        mode = new GameInputModeTracker();
        mode.ToggleManually(0);
        check(mode.IsMenu && !mode.Observe(false, 100), "custom MENU command retains manual correction and grace period");
        check(mode.Observe(false, 700) && !mode.IsMenu, "manual correction resynchronizes with confirmed gameplay");
    }
}
