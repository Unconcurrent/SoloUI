// Design: Slider.
// Look: 16 high: a 2 high Input track centred across the width, the part from minimum to value in Primary, and a 12
//   square Primary thumb centred on the value. Disabled mixes all three toward Background. SPECIFICATION.md wins on
//   any conflict; sizes are logical units, colours are theme roles.
// Feel: Pressing the track moves the thumb there and starts dragging it; dragging keeps capture outside the bounds.
//   Arrows change by the small step, PageUp and PageDown by the large step, Home and End go to the limits. The wheel
//   never changes it, so scrolling a form never moves sliders. Hover and pressed mix the thumb.

using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Adjusts a value within an inclusive horizontal range.</summary>
public partial class Slider : ChoiceControl
{
    private readonly ValueChangeEvent<EventArgs> _changed;
    private double _minimum;
    private const double _defaultMaximum = 100;
    private double _maximum = _defaultMaximum;
    private double _value;
    internal const double DefaultSmallChange = 1;
    internal const double DefaultLargeChange = 10;
    private double _smallChange = DefaultSmallChange;
    private double _largeChange = DefaultLargeChange;
    private long _smallChangeRevision;
    private long _largeChangeRevision;
    private bool _minimumDeclared;
    private bool _maximumDeclared;
    private int _gesture = -1;
    private long _touchDrag;

    /// <summary>Creates a slider with a value of zero and a maximum of 100.</summary>
    public Slider() => _changed = new(this);

    /// <summary>Gets the slider's range and value declarations.</summary>
    public static new DesignTable<Slider> DesignInfo { get; } =
        DesignTable.Extend<Slider>(ChoiceControl.DesignInfo, static () => new Slider())
            .Value(nameof(Minimum), static slider => slider.Minimum, static (slider, value) => slider.Minimum = value,
                static (Slider slider, out double value) => slider.ReadMinimum(out value),
                static slider => slider.SetMinimum(0, declared: false), WriteNumber)
            .Value(nameof(Maximum), static slider => slider.Maximum, static (slider, value) => slider.Maximum = value,
                static (Slider slider, out double value) => slider.ReadMaximum(out value),
                static slider => slider.SetMaximum(_defaultMaximum, declared: false), WriteNumber,
                initializeFirstWhen: static maximum => maximum > _defaultMaximum)
            .Value(nameof(Value), static slider => slider.Value, static (slider, value) => slider.Value = value,
                static (Slider slider, out double value) => (value = slider.Value) != 0,
                static slider => slider.Value = 0, WriteNumber)
            .Value(nameof(SmallChange), static slider => slider.SmallChange, static (slider, value) => slider.SmallChange = value,
                static (Slider slider, out double value) => (value = slider.SmallChange) != DefaultSmallChange,
                static slider => slider.SmallChange = DefaultSmallChange, WriteNumber)
            .Value(nameof(LargeChange), static slider => slider.LargeChange, static (slider, value) => slider.LargeChange = value,
                static (Slider slider, out double value) => (value = slider.LargeChange) != DefaultLargeChange,
                static slider => slider.LargeChange = DefaultLargeChange, WriteNumber)
            .Event<EventArgs>(nameof(ValueChanged), static (slider, handler) => slider.ValueChanged += handler,
                static (slider, handler) => slider.ValueChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the lower endpoint.</summary>
    public double Minimum { get => _minimum; set => SetMinimum(value, declared: true); }

    /// <summary>Gets or sets the upper endpoint.</summary>
    public double Maximum { get => _maximum; set => SetMaximum(value, declared: true); }

    private void SetMinimum(double value, bool declared)
    {
        EnsureFinite(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, _maximum);
        bool changed = Set(ref _minimum, value, Affects.Paint);
        bool declarationChanged = _minimumDeclared != declared;
        _minimumDeclared = declared;
        if (changed || declarationChanged) { DesignRangeRevision++; }
        if (changed) { Value = _value; }
        if (changed || declarationChanged) { NotifyDesignRangeChanged(); }
    }

    private void SetMaximum(double value, bool declared)
    {
        EnsureFinite(value);
        ArgumentOutOfRangeException.ThrowIfLessThan(value, _minimum);
        bool changed = Set(ref _maximum, value, Affects.Paint);
        bool declarationChanged = _maximumDeclared != declared;
        _maximumDeclared = declared;
        if (changed || declarationChanged) { DesignRangeRevision++; }
        if (changed) { Value = _value; }
        if (changed || declarationChanged) { NotifyDesignRangeChanged(); }
    }

    private bool ReadMinimum(out double value) { value = _minimum; return _minimumDeclared; }

    private bool ReadMaximum(out double value) { value = _maximum; return _maximumDeclared; }

    /// <summary>Gets or sets the current value, clamped to the current range.</summary>
    public double Value
    {
        get => _value;
        set
        {
            EnsureFinite(value);
            if (Set(ref _value, Math.Clamp(value, _minimum, _maximum), Affects.Paint))
            {
                DesignRangeRevision++;
                _changed.Raise(EventArgs.Empty);
                NotifyDesignRangeChanged();
            }
        }
    }

    internal long DesignRangeRevision { get; private set; }

    private void NotifyDesignRangeChanged() => Window?.ActiveDesignSurface?.SliderRangeChanged?.Invoke(this);

    /// <summary>Gets or sets the increment used by an arrow key.</summary>
    public double SmallChange { get => _smallChange; set => SetIncrement(ref _smallChange, value, ref _smallChangeRevision); }

    /// <summary>Gets or sets the increment used by Page Up and Page Down.</summary>
    public double LargeChange { get => _largeChange; set => SetIncrement(ref _largeChange, value, ref _largeChangeRevision); }

    internal long DesignSmallChangeRevision => _smallChangeRevision;
    internal long DesignLargeChangeRevision => _largeChangeRevision;

    private void SetIncrement(ref double field, double value, ref long revision)
    {
        if (Set(ref field, Positive(value), Affects.None))
        {
            revision++;
            NotifyDesignRangeChanged();
        }
    }

    /// <summary>Occurs when the effective value changes.</summary>
    public event UIHandler<EventArgs>? ValueChanged { add => _changed.Add(value); remove => _changed.Remove(value); }

    /// <inheritdoc/>
    protected override SizeF MeasureChoice(SizeF available) => new(120, 16);

    internal bool CanProjectResize => GetType() == typeof(Slider) && ErrorText.Length == 0;

    internal SizeF MeasureDesignResize(SizeF available) => MeasureChoice(available);

    internal void PaintDesignResize(in PaintContext context, RectangleF bounds)
    {
        PaintFrameBackground(context, bounds);
        Visuals.PreparedPrimitives.Commands commands = default;
        PrepareChoice(ref commands, context, ChoicePaintBounds(bounds.Size));
        commands.Paint(context);
    }

    private protected override void PrepareChoice(ref Visuals.PreparedPrimitives.Commands commands, in PaintContext context,
        RectangleF bounds)
    {
        var theme = context.Theme;
        float side = GripSide(bounds);
        float travel = Math.Max(0, bounds.Width - side);
        double range = _maximum - _minimum;
        double fraction = range == 0 ? 0 : double.IsInfinity(range)
            ? (_value / 2 - _minimum / 2) / (_maximum / 2 - _minimum / 2) : (_value - _minimum) / range;
        float offset = (float)(travel * fraction);
        var track = new RectangleF(side / 2, (bounds.Height - 2) / 2, travel, 2);
        commands.Box(track, context.StateColor(ErrorText.Length == 0 ? theme.Input : theme.Destructive));
        commands.Box(new(track.X, track.Y, offset, 2), context.StateColor(theme.Primary));
        commands.Box(new(offset, (bounds.Height - side) / 2, side, side), context.StateColor(theme.Primary));
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (_touchDrag == 0 && e.Button == PointerButton.Left && ChoiceBounds.Contains(point))
        {
            _gesture = e.Gesture;
            MoveTo(point.X);
            e.Handled = true;
        }

        return default;
    }

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture.Kind != TouchGestures.Drag) { return; }
        var origin = WindowOrigin;
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            var start = new PointF(gesture.Start.X - origin.X, gesture.Start.Y - origin.Y);
            if (_touchDrag != 0 || Surface?.Router.Capture == this || !ChoiceBounds.Contains(start)) { return; }
            _touchDrag = gesture.ContactId;
        }
        if (_touchDrag != gesture.ContactId) { return; }
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled) { _touchDrag = 0; }
        if (gesture.Phase != TouchGesturePhase.Cancelled) { MoveTo(gesture.Position.X - origin.X); }
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        if (e.Gesture == _gesture && (e.Buttons & PointerButtons.Left) != 0 && Surface?.Router.Capture == this)
        {
            MoveTo(e.GetPosition(this).X);
            e.Handled = true;
        }

        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (e.Modifiers == KeyModifiers.None)
        {
            double? next = e.Key switch
            {
                Key.Left or Key.Down => _value - _smallChange,
                Key.Right or Key.Up => _value + _smallChange,
                Key.PageDown => _value - _largeChange,
                Key.PageUp => _value + _largeChange,
                Key.Home => _minimum,
                Key.End => _maximum,
                _ => null,
            };
            if (next is double requested)
            {
                Value = Math.Clamp(requested, _minimum, _maximum);
                e.Handled = true;
            }
        }

        return default;
    }

    private void MoveTo(float position)
    {
        var bounds = ChoiceBounds;
        float side = GripSide(bounds);
        float travel = bounds.Width - side;
        double ratio = travel <= 0 ? 0 : Math.Clamp(((double)position - (side / 2)) / travel, 0, 1);
        Value = ratio == 0 ? _minimum : ratio == 1 ? _maximum :
            Math.Clamp((1 - ratio) * _minimum + ratio * _maximum, _minimum, _maximum);
    }

    private protected static float GripSide(RectangleF bounds) => Math.Min(12, Math.Min(bounds.Width, bounds.Height));

    private static string WriteNumber(DesignWriteContext context, double value) =>
        value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "d";

    private static void EnsureFinite(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    private static double Positive(double value)
    {
        EnsureFinite(value);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        return value;
    }
}

