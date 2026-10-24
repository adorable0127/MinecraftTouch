using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinecraftTouch.Services;

internal static class ThemeService
{
    public static void Apply(bool dark)
    {
        var iconName = dark ? "app-dark.ico" : "app.ico";
        var iconUri = new Uri("pack://application:,,,/MinecraftTouch;component/Resources/" + iconName);
        // 窗口/任务栏图标：保留完整 ico 解码器，让系统按需要的尺寸选帧。
        var icon = BitmapFrame.Create(iconUri);
        icon.Freeze();
        Application.Current.Resources["ToolIcon"] = icon;
        // 界面内 40x40 的大图标：取 ico 中最大的一帧，避免只拿到第一帧 16x16 而发糊。
        var decoder = new IconBitmapDecoder(iconUri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var large = decoder.Frames[0];
        foreach (var frame in decoder.Frames)
            if (frame.PixelWidth > large.PixelWidth) large = frame;
        large.Freeze();
        Application.Current.Resources["ToolIconLarge"] = large;
        void Set(string key, string value) => Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        Set("SideBrush", dark ? "#0D141D" : "#F1F5F4");
        Set("PanelBrush", dark ? "#17222E" : "#FFFFFF");
        Set("TextPrimaryBrush", dark ? "#ECF4F2" : "#192D2A");
        Set("TextSecondaryBrush", dark ? "#A7B9B5" : "#566D66");
        Set("DividerBrush", dark ? "#2A3B47" : "#D6E2DD");
        Set("BorderBrush2", dark ? "#48636A" : "#9AB4AB");
        Set("BorderHoverBrush", dark ? "#70DFBE" : "#147D70");
        Set("AccentBrush", dark ? "#70DFBE" : "#096B5D");
        Set("DangerBrush", dark ? "#FCA5A5" : "#B91C1C");
        Set("HoverBrush", dark ? "#233943" : "#E0ECE7");
        // 自绘主窗口标题栏。颜色与当前主题同步，不依赖 Windows 系统标题栏主题。
        Set("TitleBarBrush", dark ? "#111B24" : "#FBFDFC");
        Set("TitleBarBorderBrush", dark ? "#2A3B47" : "#D7E3DE");
        Set("TitleButtonHoverBrush", dark ? "#243640" : "#E9F2EE");
        Set("TitleButtonPressedBrush", dark ? "#314852" : "#DCE9E4");
        Set("TitleCloseHoverBrush", "#C42B1C");
        Set("TitleClosePressedBrush", "#A52015");
        Set("SliderTrackBrush", dark ? "#2B3C43" : "#DCE5E1");
        Set("SliderActiveBrush", dark ? "#5ED4B4" : "#45AF91");
        Set("SliderTickBrush", dark ? "#5D7779" : "#AABAB4");
        Set("SliderThumbFillBrush", dark ? "#17222E" : "#FFFFFF");
        Set("SliderThumbRingBrush", dark ? "#70DFBE" : "#147D70");
    }
}
