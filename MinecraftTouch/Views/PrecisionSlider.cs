using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MinecraftTouch.Views;

/// <summary>
/// 自绘、触屏优先的精细滑块。
/// 不使用 WPF 默认 Slider/Track/Thumb 模板，轨道、刻度、进度和滑块都由 OnRender 绘制。
/// 拖动时把手指/鼠标移到轨道上方或下方，会自动降低横向增益，便于精细调整。
/// </summary>
internal sealed class PrecisionSlider : FrameworkElement
{
    private const double ThumbRadius = 12.0;
    private const double TrackThickness = 7.0;
    private const double TrackY = 18.0;
    private const double TickTop = 30.0;
    private const double FineDragThreshold = 30.0;

    private readonly double _minimum;
    private readonly double _maximum;
    private readonly double _step;
    private double _value;
    private double _dragRawValue;
    private Point _lastDragPoint;
    private double _dragAnchorY;
    private bool _dragging;
    private bool _touchDragging;
    private int _activeTouchId = -1;
    private bool _hover;

    public PrecisionSlider(double minimum, double maximum, double step, double value)
    {
        if (!Services.Compatibility.IsFinite(minimum) || !Services.Compatibility.IsFinite(maximum) || maximum <= minimum)
            throw new ArgumentOutOfRangeException(nameof(maximum));
        if (!Services.Compatibility.IsFinite(step) || step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step));

        _minimum = minimum;
        _maximum = maximum;
        _step = step;
        _value = Clamp(value);

        Height = 44;
        MinWidth = 160;
        Focusable = true;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;

        MouseEnter += (_, _) => { _hover = true; InvalidateVisual(); };
        MouseLeave += (_, _) => { _hover = false; InvalidateVisual(); };
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    public double Minimum => _minimum;
    public double Maximum => _maximum;
    public double Step => _step;

    /// <summary>
    /// 程序写入 Value 时保留精确值；只有用户拖动/键盘操作时才按 Step 对齐。
    /// </summary>
    public double Value
    {
        get => _value;
        set => SetValueCore(value, snapToStep: false);
    }

    public event EventHandler? ValueChanged;

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = ActualWidth;
        if (width <= ThumbRadius * 2 + 8) return;

        var left = TrackLeft;
        var right = TrackRight;
        var trackWidth = right - left;
        var ratio = (_value - _minimum) / (_maximum - _minimum);
        ratio = Services.Compatibility.Clamp(ratio, 0, 1);
        var thumbX = left + ratio * trackWidth;

        var trackBrush = GetBrush("SliderTrackBrush", Color.FromRgb(220, 229, 225));
        var activeBrush = GetBrush("SliderActiveBrush", Color.FromRgb(69, 175, 145));
        var tickBrush = GetBrush("SliderTickBrush", Color.FromRgb(170, 186, 180));
        var thumbFill = GetBrush("SliderThumbFillBrush", Colors.White);
        var thumbRing = GetBrush("SliderThumbRingBrush", Color.FromRgb(20, 125, 112));

        if (!IsEnabled)
        {
            trackBrush = WithOpacity(trackBrush, 0.45);
            activeBrush = WithOpacity(activeBrush, 0.35);
            tickBrush = WithOpacity(tickBrush, 0.35);
            thumbFill = WithOpacity(thumbFill, 0.55);
            thumbRing = WithOpacity(thumbRing, 0.45);
        }

        // 轨道：圆头、较厚，触屏时比系统默认细线更容易辨认。
        var trackPen = new Pen(trackBrush, TrackThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var activePen = new Pen(activeBrush, TrackThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawLine(trackPen, new Point(left, TrackY), new Point(right, TrackY));
        if (thumbX > left + 0.1)
            dc.DrawLine(activePen, new Point(left, TrackY), new Point(thumbX, TrackY));

        // 视觉刻度不强制和 Step 一一对应；步进很多时抽样显示，避免密成一条线。
        var stepCount = (_maximum - _minimum) / _step;
        var segments = stepCount <= 24 ? Math.Max(1, (int)Math.Round(stepCount)) : 24;
        var tickPen = new Pen(tickBrush, 1.0);
        for (var i = 0; i <= segments; i++)
        {
            var x = left + trackWidth * i / segments;
            var major = i == 0 || i == segments || i % 5 == 0;
            var h = major ? 8.0 : 5.0;
            var p = major ? new Pen(WithOpacity(tickBrush, 0.9), 1.2) : tickPen;
            dc.DrawLine(p, new Point(x, TickTop), new Point(x, TickTop + h));
        }

        // 拖动时显示轻微外光圈，明确当前正在调整哪个参数。
        if (_dragging || IsKeyboardFocused)
        {
            var focus = WithOpacity(activeBrush, _dragging ? 0.18 : 0.12);
            dc.DrawEllipse(focus, null, new Point(thumbX, TrackY), ThumbRadius + 6, ThumbRadius + 6);
        }

        // 很轻的阴影，不依赖 Effect，保持在低配设备上也足够轻量。
        var shadow = new SolidColorBrush(Color.FromArgb(_dragging ? (byte)42 : (byte)28, 0, 0, 0));
        shadow.Freeze();
        dc.DrawEllipse(shadow, null, new Point(thumbX, TrackY + 2), ThumbRadius + 1, ThumbRadius + 1);

        var ringWidth = _dragging ? 3.0 : (_hover || IsKeyboardFocused ? 2.6 : 2.2);
        dc.DrawEllipse(thumbFill, new Pen(thumbRing, ringWidth), new Point(thumbX, TrackY), ThumbRadius, ThumbRadius);

        // 中央一点让小幅移动更容易看出来，同时保持极简外观。
        dc.DrawEllipse(WithOpacity(activeBrush, _dragging ? 0.95 : 0.55), null,
            new Point(thumbX, TrackY), _dragging ? 2.6 : 2.0, _dragging ? 2.6 : 2.0);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled || _touchDragging) return;

        Focus();
        var point = e.GetPosition(this);
        BeginDrag(point, isTouch: false);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _touchDragging || e.LeftButton != MouseButtonState.Pressed) return;
        ContinueDrag(e.GetPosition(this), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging || _touchDragging) return;
        EndDrag();
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging && !_touchDragging) EndDrag();
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (!IsEnabled || _touchDragging) return;

        Focus();
        _touchDragging = true;
        _activeTouchId = e.TouchDevice.Id;
        var point = e.GetTouchPoint(this).Position;
        BeginDrag(point, isTouch: true);
        e.TouchDevice.Capture(this);
        e.Handled = true;
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        if (!_touchDragging || e.TouchDevice.Id != _activeTouchId) return;
        ContinueDrag(e.GetTouchPoint(this).Position, forceFine: false);
        e.Handled = true;
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        if (!_touchDragging || e.TouchDevice.Id != _activeTouchId) return;
        e.TouchDevice.Capture(null);
        EndDrag();
        _touchDragging = false;
        _activeTouchId = -1;
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        if (_touchDragging && e.TouchDevice.Id == _activeTouchId)
        {
            EndDrag();
            _touchDragging = false;
            _activeTouchId = -1;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsEnabled) return;

        double? next = null;
        switch (e.Key)
        {
            case Key.Left:
            case Key.Down:
                next = _value - _step;
                break;
            case Key.Right:
            case Key.Up:
                next = _value + _step;
                break;
            case Key.PageDown:
                next = _value - _step * 10;
                break;
            case Key.PageUp:
                next = _value + _step * 10;
                break;
            case Key.Home:
                next = _minimum;
                break;
            case Key.End:
                next = _maximum;
                break;
        }

        if (next.HasValue)
        {
            SetInteractiveValue(next.Value);
            e.Handled = true;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!IsEnabled || !IsMouseOver) return;
        SetInteractiveValue(_value + (e.Delta > 0 ? _step : -_step));
        e.Handled = true;
    }

    private void BeginDrag(Point point, bool isTouch)
    {
        _dragging = true;
        _dragAnchorY = point.Y;
        SetValueFromAbsoluteX(point.X);
        _dragRawValue = _value;
        _lastDragPoint = point;
        InvalidateVisual();
    }

    private void ContinueDrag(Point point, bool forceFine)
    {
        var width = Math.Max(1.0, TrackRight - TrackLeft);
        var dx = point.X - _lastDragPoint.X;
        var verticalDistance = Math.Abs(point.Y - _dragAnchorY);

        // 沿轨道正常 1:1；离轨越远，增益越低。触摸时不需要额外按钮就能做 0.1x 级精调。
        var precision = verticalDistance <= FineDragThreshold
            ? 1.0
            : Math.Max(0.06, FineDragThreshold / verticalDistance);
        if (forceFine) precision *= 0.1;

        _dragRawValue += dx / width * (_maximum - _minimum) * precision;
        _dragRawValue = Clamp(_dragRawValue);
        SetInteractiveValue(_dragRawValue);
        _lastDragPoint = point;
    }

    private void EndDrag()
    {
        _dragging = false;
        InvalidateVisual();
    }

    private void SetValueFromAbsoluteX(double x)
    {
        var width = Math.Max(1.0, TrackRight - TrackLeft);
        var ratio = Services.Compatibility.Clamp((x - TrackLeft) / width, 0, 1);
        SetInteractiveValue(_minimum + ratio * (_maximum - _minimum));
    }

    private void SetInteractiveValue(double value)
    {
        var units = Math.Round((value - _minimum) / _step, MidpointRounding.AwayFromZero);
        var snapped = _minimum + units * _step;
        SetValueCore(snapped, snapToStep: false);
    }

    private void SetValueCore(double value, bool snapToStep)
    {
        if (!Services.Compatibility.IsFinite(value)) return;
        if (snapToStep)
        {
            var units = Math.Round((value - _minimum) / _step, MidpointRounding.AwayFromZero);
            value = _minimum + units * _step;
        }

        value = Clamp(value);
        // 防止 0.30000000000004 一类浮点尾巴进入文本框。
        value = Math.Round(value, 6, MidpointRounding.AwayFromZero);
        if (Math.Abs(_value - value) < 0.0000001) return;

        _value = value;
        InvalidateVisual();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private double Clamp(double value) => Services.Compatibility.Clamp(value, _minimum, _maximum);

    private double TrackLeft => ThumbRadius + 3;
    private double TrackRight => Math.Max(TrackLeft + 1, ActualWidth - ThumbRadius - 3);

    private static Brush GetBrush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush) return brush;
        var result = new SolidColorBrush(fallback);
        result.Freeze();
        return result;
    }

    private static Brush WithOpacity(Brush source, double opacity)
    {
        var clone = source.CloneCurrentValue();
        clone.Opacity *= opacity;
        if (clone.CanFreeze) clone.Freeze();
        return clone;
    }
}
