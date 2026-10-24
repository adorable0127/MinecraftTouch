using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MinecraftTouch.Services;
public static class MotionService
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(MotionService), new PropertyMetadata(false, OnEnabled));
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    private static bool Animate => SettingsStore.Current.AnimationsEnabled && SystemParameters.ClientAreaAnimation;
    private static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button || !(bool)e.NewValue) return;
        button.MouseEnter += (_, _) => Scale(button, 1.025, 140);
        button.MouseLeave += (_, _) => Scale(button, 1, 180);
        button.PreviewMouseLeftButtonDown += (_, _) => Scale(button, .97, 80);
        button.PreviewMouseLeftButtonUp += (_, _) => Scale(button, 1, 170);
        button.LostMouseCapture += (_, _) => Scale(button, 1, 120);
        button.IsEnabledChanged += (_, _) => { if (!button.IsEnabled) Scale(button, 1, 80); };
    }
    private static void Scale(FrameworkElement element, double value, int ms)
    {
        if (element.RenderTransform is not ScaleTransform transform)
        {
            transform = new ScaleTransform(1, 1); element.RenderTransform = transform;
            element.RenderTransformOrigin = new Point(.5, .5);
        }
        if (!Animate)
        {
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, null); transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            transform.ScaleX = transform.ScaleY = 1; return;
        }
        var animation = new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }
    public static void Press(FrameworkElement element, bool down) => Scale(element, down ? .94 : 1, down ? 65 : 150);
    public static void Reset(FrameworkElement element)
    {
        if (element.RenderTransform is not ScaleTransform transform) return;
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, null); transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        transform.ScaleX = transform.ScaleY = 1;
    }
    public static void Enter(FrameworkElement element)
    {
        if (!Animate) return;
        var move = new TranslateTransform(); element.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(280))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
    }
}
