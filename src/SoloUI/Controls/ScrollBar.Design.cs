namespace SoloUI.Controls;

public partial class ScrollBar
{
    private const float _defaultMaximum = 100;
    private const float _defaultViewport = 10;
    private const float _defaultSmallChange = 1;

    /// <summary>Gets the scroll bar's setup values and change event.</summary>
    public static new DesignTable<ScrollBar> DesignInfo { get; } = DesignTable.Extend<ScrollBar>(
            Control.DesignInfo, static () => new ScrollBar())
        .Value(nameof(Orientation), static bar => bar.Orientation, static (bar, value) => bar.Orientation = value,
            static (ScrollBar bar, out Orientation value) => (value = bar._orientation) != Orientation.Vertical,
            static bar => bar.Orientation = Orientation.Vertical, static (_, value) => $"global::SoloUI.Orientation.{value}")
        .Value(nameof(Minimum), static bar => bar.Minimum, static (bar, value) => bar.Minimum = value,
            static (ScrollBar bar, out float value) => (value = bar._minimum) != 0,
            static bar => bar.Minimum = 0, CodeWriters.Number)
        .Value(nameof(Maximum), static bar => bar.Maximum, static (bar, value) => bar.Maximum = value,
            static (ScrollBar bar, out float value) => (value = bar._maximum) != _defaultMaximum,
            static bar => bar.Maximum = _defaultMaximum, CodeWriters.Number)
        .Value(nameof(ViewportSize), static bar => bar.ViewportSize, static (bar, value) => bar.ViewportSize = value,
            static (ScrollBar bar, out float value) => (value = bar._viewportSize) != _defaultViewport,
            static bar => bar.ViewportSize = _defaultViewport, CodeWriters.Number)
        .Value(nameof(SmallChange), static bar => bar.SmallChange, static (bar, value) => bar.SmallChange = value,
            static (ScrollBar bar, out float value) => (value = bar._smallChange) != _defaultSmallChange,
            static bar => bar.SmallChange = _defaultSmallChange, CodeWriters.Number)
        .Value(nameof(Value), static bar => bar.Value, static (bar, value) => bar.Value = value,
            static (ScrollBar bar, out float value) => bar.TryGetRequestedValue(out value),
            static bar => bar.ResetValue(), CodeWriters.Number)
        .Event<EventArgs>(nameof(ValueChanged), static (bar, handler) => bar.ValueChanged += handler,
            static (bar, handler) => bar.ValueChanged -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private bool TryGetRequestedValue(out float value)
    {
        value = _requestedValue.GetValueOrDefault();
        return _requestedValue.HasValue;
    }

    private void ResetValue() => SetRequestedPosition(null, 0);

    internal enum DesignField { Minimum, Maximum, ViewportSize, SmallChange, Value }

    internal int DesignRangeRevision { get; private set; }
    internal int DesignStepRevision { get; private set; }
    internal DesignRange LiveDesignRange => new(_minimum, _maximum, _viewportSize, _requestedValue, _value);

    private void NoteDesignChange(bool step)
    {
        if (IsInternalChild) { return; }
        if (step) { DesignStepRevision++; }
        else { DesignRangeRevision++; }
        Window?.ActiveDesignSurface?.StandaloneScrollBarChanged?.Invoke(this);
    }

    internal static float DefaultDesignValue(DesignField field) => field switch
    {
        DesignField.Maximum => _defaultMaximum,
        DesignField.ViewportSize => _defaultViewport,
        DesignField.SmallChange => _defaultSmallChange,
        _ => 0,
    };

    internal static float ValidateDesignValue(DesignField field, float value) =>
        field is DesignField.ViewportSize or DesignField.SmallChange ? NotNegative(value) : Finite(value);

    internal void RestoreDesignRange(DesignField field, DesignRange range)
    {
        switch (field)
        {
            case DesignField.Minimum: SetBound(ref _minimum, Finite(range.Minimum), range.Effective); break;
            case DesignField.Maximum: SetBound(ref _maximum, Finite(range.Maximum), range.Effective); break;
            case DesignField.ViewportSize: SetBound(ref _viewportSize, NotNegative(range.Viewport), range.Effective); break;
            case DesignField.Value: SetRequestedPosition(range.Request, range.Effective); break;
            default: throw new ArgumentOutOfRangeException(nameof(field));
        }
    }

    internal readonly record struct DesignRange(float Minimum, float Maximum, float Viewport, float? Request, float Effective)
    {
        internal static DesignRange Default => new(0, _defaultMaximum, _defaultViewport, null, 0);

        internal DesignRange Apply(DesignField field, float? request)
        {
            float value = ValidateDesignValue(field, request ?? DefaultDesignValue(field));
            var range = field switch
            {
                DesignField.Minimum => this with { Minimum = value },
                DesignField.Maximum => this with { Maximum = value },
                DesignField.ViewportSize => this with { Viewport = value },
                DesignField.Value => this with { Request = request },
                _ => throw new ArgumentOutOfRangeException(nameof(field)),
            };
            float position = field == DesignField.Value ? value : Effective;
            return range with { Effective = ClampPosition(position, range.Minimum, range.Maximum, range.Viewport) };
        }
    }
}
