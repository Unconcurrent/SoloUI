using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>A color swatch that opens an editor for choosing an RGB color.</summary>
/// <remarks>Apply accepts the draft. Escape, Cancel and outside dismissal leave the current value intact.</remarks>
public sealed partial class ColorPicker : ButtonBase
{
    private static readonly Icon _chevron = Lucide.Get("chevron-down");
    private readonly ColorSwatch _sample = new();
    private readonly ValueChangeEvent<EventArgs> _valueChanged;
    private PickerPopup? _popup;
    private Color _value = Color.Black;

    /// <summary>Creates a color picker with a black swatch.</summary>
    public ColorPicker()
    {
        _valueChanged = new(this);
        _sample.Value = _value;
        AddPart(_sample, above: true);
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint) => Cursor ?? (IsEnabledInTree ? Input.Cursor.Hand : null);

    /// <summary>Gets the picker value and change event declarations.</summary>
    public static new DesignTable<ColorPicker> DesignInfo { get; } =
        DesignTable.Extend<ColorPicker>(ButtonBase.DesignInfo, static () => new ColorPicker())
            .Value(nameof(Value), static picker => picker.Value, static (picker, value) => picker.Value = value,
                static (ColorPicker picker, out Color value) => (value = picker.Value) != Color.Black,
                static picker => picker.Value = Color.Black, CodeWriters.Color)
            .Event<EventArgs>(nameof(ValueChanged), static (picker, handler) => picker.ValueChanged += handler,
                static (picker, handler) => picker.ValueChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the current opaque RGB color.</summary>
    /// <exception cref="ArgumentException">The value has an alpha channel below 255.</exception>
    public Color Value
    {
        get => _value;
        set
        {
            if (value.A != 255) { throw new ArgumentException("The picker requires an opaque RGB color.", nameof(value)); }
            VerifyMutable();
            if (_value.ToArgb() == value.ToArgb()) { return; }
            _value = value;
            _sample.Value = value;
            _valueChanged.Raise(EventArgs.Empty);
        }
    }

    /// <summary>Occurs when the committed color changes.</summary>
    public event UIHandler<EventArgs>? ValueChanged { add => _valueChanged.Add(value); remove => _valueChanged.Remove(value); }

    // The surrounding hex field must also hear an accepted unchanged color after invalid text has been entered.
    internal Action<Color>? Accepted { get; set; }

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) => new(52, Math.Max(26, EffectiveTheme.Metrics.ControlHeight));

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size) =>
        _sample.ArrangeExact(new(5, 4, Math.Max(0, size.Width - 23), Math.Max(0, size.Height - 8)));

    /// <inheritdoc/>
    protected override void OnPaint(in PaintContext context)
    {
        var bounds = LocalBounds;
        var theme = context.Theme;
        context.Canvas.FillRoundedRectangle(bounds, theme.Metrics.CornerRadius, context.StateColor(theme.Input));
        context.Canvas.DrawRoundedRectangle(RectangleF.Inflate(bounds, -.5f, -.5f), theme.Metrics.CornerRadius, theme.Border);
        context.Canvas.DrawIcon(_chevron, new(bounds.Right - 16, (bounds.Height - 12) / 2, 12, 12), theme.Foreground);
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Button != PointerButton.Left) { return default; }
        e.Handled = true;
        return TogglePicker(e.Invocation);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (e.Modifiers == KeyModifiers.None && e.Key is Key.Space or Key.Enter or Key.NumpadEnter)
        {
            e.Handled = true;
            return e.IsRepeat ? default : TogglePicker(e.Invocation);
        }
        return base.OnKeyDown(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnClick(ActivationEventArgs e) => TogglePicker(e.Invocation);

    internal override bool UsesDefaultTouchActivation => false;

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => TouchGestures.Tap;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture) => RunTouchCommand(in gesture, TogglePicker);

    private ValueTask TogglePicker(InvocationContext invocation)
    {
        if (!CanTakeInput || Window is not { } window || Surface?.Host is not { IsRetiring: false } host) { return default; }
        var opener = new PopupOpener(this);
        if (opener.TryToggle(invocation)) { return default; }

        Focus();
        if (_popup is null || _popup.IsDisposed)
        {
            _popup = new PickerPopup(this);
            window.Popups.Add(_popup);
        }

        _popup.Reset(Value);
        var opened = _popup.OpenFrom(opener, this, invocation);
        if (!opened.IsSuccess)
        {
            return invocation.Kind == InvocationKind.Accessibility ? default
                : host.Application.ReportBuiltInFailureAsync(this, opened.Error);
        }
        _popup.FocusHex();
        return default;
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        CleanupFailures failures = default;
        if (_popup is { } popup)
        {
            _popup = null;
            failures.Add(window.Popups.RemoveCapturing(popup, out _));
            failures.Capture(popup, static value => value.Dispose());
        }
        failures.Capture(window, DetachBase);
        failures.ThrowIfAny();
    }

    private void DetachBase(Window window) => base.OnDetached(window);

    private void Accept(Color draft)
    {
        Value = draft;
        if (!IsDisposingOrDisposed) { Accepted?.Invoke(draft); }
    }
}
