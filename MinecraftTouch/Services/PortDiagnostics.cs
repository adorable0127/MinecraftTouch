using System.Diagnostics;
namespace MinecraftTouch.Services;
internal static class LauncherLogService { internal static void AppendLine(string message) => AppLog.Write(message); }
internal static class ToastService { internal static void ShowWarning(string message) => AppLog.Write(message); }
