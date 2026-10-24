using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MinecraftTouch.Views;

/// <summary>Slider + exact numeric input; invalid text blocks saving instead of silently reverting.</summary>
internal sealed class NumericSetting : Grid
{
    private readonly PrecisionSlider _slider;
    private readonly TextBox _input;
    private readonly double _min, _max, _step;
    private bool _syncing;
    public string Label { get; }
    public bool IsValid { get; private set; } = true;
    public double Value => _slider.Value;
    public event Action? Changed;
    public NumericSetting(string label, string unit, double min, double max, double step, double value)
    {
        Label = label; _min = min; _max = max; _step = step;
        Margin = new Thickness(0, 8, 0, 10);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        _slider = new PrecisionSlider(min, max, step, value)
        {
            Margin = new Thickness(4, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"{min}–{max} {unit}；步进 {step}。拖动即可调整；拖动时向轨道上/下移可降低灵敏度进行精调，鼠标按住 Shift 也可精调。"
        };
        SetColumn(_slider, 1); Children.Add(_slider);
        _input = new TextBox { Text = value.ToString("0.##", CultureInfo.CurrentCulture), Padding = new Thickness(6),
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            ToolTip = $"{min}–{max} {unit}；步进 {step}。可直接输入；↑ / ↓ 微调。" };
        System.Windows.Automation.AutomationProperties.SetName(_input, label + "，" + unit);
        System.Windows.Automation.AutomationProperties.SetName(_slider, label);
        SetColumn(_input, 3); Children.Add(_input);
        void AddStep(string labelText, int column, double direction)
        {
            var b = new Button { Content = labelText, Padding = new Thickness(0), Margin = new Thickness(3, 0, 3, 0), MinHeight = 32 };
            SetColumn(b, column); Children.Add(b);
            b.Click += (_, _) => SetValue(Value + direction * step);
        }
        AddStep("−", 2, -1); AddStep("+", 4, 1);
        _slider.ValueChanged += (_, _) => { if (!_syncing) SetValue(_slider.Value); };
        _input.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            IsValid = double.TryParse(_input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var n) &&
                Services.Compatibility.IsFinite(n) && n >= min && n <= max;
            if (IsValid)
            {
                _syncing = true; _slider.Value = n; _syncing = false;
                _input.SetResourceReference(Control.BorderBrushProperty, "BorderBrush2");
                Changed?.Invoke();
            }
            else _input.SetResourceReference(Control.BorderBrushProperty, "DangerBrush");
        };
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Up && e.Key != Key.Down) return;
            SetValue(Value + (e.Key == Key.Up ? step : -step)); e.Handled = true;
        };
    }
    public void SetValue(double value)
    {
        _syncing = true;
        _slider.Value = Math.Round(Services.Compatibility.Clamp(value, _min, _max), 2);
        _input.Text = _slider.Value.ToString("0.##", CultureInfo.CurrentCulture);
        IsValid = true; _input.SetResourceReference(Control.BorderBrushProperty, "BorderBrush2");
        _syncing = false; Changed?.Invoke();
    }
}
