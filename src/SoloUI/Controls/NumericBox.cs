// Design: NumericBox.
// Look: TextBox field with the number right-aligned in tabular figures and an 18 wide spinner at the end, separated by
//   a 1 px Input line, holding a chevron-up and a chevron-down, each half the height, MutedForeground.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Up and Down step by Step, PageUp and PageDown by ten steps; arrows and spinner buttons repeat while held
//   after 400 ms every 50 ms. The wheel steps only while it has keyboard focus. Text parses and formats with
//   CultureInfo. Standalone Enter or focus loss commits a value clamped to the range or restores the preceding value.
//   An explicit editor session retains its draft for the caller's validation.

using System.Drawing;
using System.Globalization;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>A culture-aware decimal field with a bounded value and repeatable step controls.</summary>
public partial class NumericBox : TextField, ICellEditor<decimal>
{
    private readonly ValueChangeEvent<EventArgs> _valueChanged;
    private readonly Spinner _up;
    private readonly Spinner _down;
    private readonly Action<NumericBox, int>? _stepDraft;
    private decimal? _minimum;
    private decimal? _maximum;
    private decimal? _step;
    private decimal _value;
    private int _minimumDecimalDigits;
    private int _maximumDecimalDigits = 28;
    private bool _declaredValue;
    private FieldDraft _draft;
    private int _valueRevision;
    private CultureInfo? _culture;

    /// <summary>Creates a numeric field at zero with step one.</summary>
    public NumericBox() : this(null) { }

    // Design editors can preserve the member's numeric type while using the real field and steppers.
    internal NumericBox(Action<NumericBox, int>? stepDraft) : base(new TextDocument(), multiline: false)
    {
        _stepDraft = stepDraft;
        _valueChanged = new(this, DeliverValueChanged);
        _up = new(this, 1);
        _down = new(this, -1);
        Entry.HorizontalAlignment = Alignment.End;
        Entry.TabularDigits = true;
        Composition.Add(new Visuals.PreparedFills(ResolveSpinnerRule, translates: true), CompositionLayer.Overlay);
        AddPart(_up, above: true);
        AddPart(_down, above: true);
        FormatValue();
    }

    /// <summary>Gets numeric declarations, culture and notification metadata.</summary>
    public static new DesignTable<NumericBox> DesignInfo { get; } =
        DesignTable.Extend<NumericBox>(TextField.DesignInfo, static () => new NumericBox())
            .Value(nameof(Minimum), static box => box.Minimum, static (box, value) => box.Minimum = value,
                static (NumericBox box, out decimal value) => box.ReadMinimum(out value), static box => box.SetMinimum(null), WriteDecimal)
            .Value(nameof(Maximum), static box => box.Maximum, static (box, value) => box.Maximum = value,
                static (NumericBox box, out decimal value) => box.ReadMaximum(out value), static box => box.SetMaximum(null), WriteDecimal)
            .Value(nameof(Step), static box => box.Step, static (box, value) => box.Step = value,
                static (NumericBox box, out decimal value) => box.ReadStep(out value), static box => box.ResetStep(), WriteDecimal)
            .Value(nameof(MaximumDecimalDigits), static box => box.MaximumDecimalDigits,
                static (box, value) => box.MaximumDecimalDigits = value,
                static (NumericBox box, out int value) => (value = box.MaximumDecimalDigits) != 28,
                static box => box.MaximumDecimalDigits = 28, CodeWriters.WholeNumber)
            .Value(nameof(MinimumDecimalDigits), static box => box.MinimumDecimalDigits,
                static (box, value) => box.MinimumDecimalDigits = value,
                static (NumericBox box, out int value) => (value = box.MinimumDecimalDigits) != 0,
                static box => box.MinimumDecimalDigits = 0, CodeWriters.WholeNumber)
            .Value(nameof(Value), static box => box.Value, static (box, value) => box.Value = value,
                static (NumericBox box, out decimal value) => box.ReadValue(out value), static box => box.SetValue(0, false), WriteDecimal)
            .Value(nameof(Culture), static box => box.Culture, static (box, value) => box.Culture = value,
                static (NumericBox box, out CultureInfo value) => box.ReadCulture(out value), static box => box.ResetCulture(),
                FieldCulture.Write)
            .Event<EventArgs>(nameof(ValueChanged), static (box, handler) => box.ValueChanged += handler,
                static (box, handler) => box.ValueChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the lower bound for committed values.</summary>
    public decimal Minimum { get => _minimum ?? decimal.MinValue; set => SetMinimum(value); }

    /// <summary>Gets or sets the upper bound for committed values.</summary>
    public decimal Maximum { get => _maximum ?? decimal.MaxValue; set => SetMaximum(value); }

    /// <summary>Gets or sets the minimum displayed fractional digits. The default is zero.</summary>
    public int MinimumDecimalDigits
    {
        get => _minimumDecimalDigits;
        set
        {
            VerifyMutable();
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, _maximumDecimalDigits);
            if (value == _minimumDecimalDigits) { return; }
            _minimumDecimalDigits = value;
            FormatValue();
            NotifyDesignRangeChanged();
        }
    }

    /// <summary>Gets or sets the fractional digit limit, from zero to 28. The default is 28.</summary>
    /// <remarks>Extra digits are accepted in a draft and rounded on commit. Midpoints round away from zero.</remarks>
    public int MaximumDecimalDigits
    {
        get => _maximumDecimalDigits;
        set
        {
            VerifyMutable();
            ArgumentOutOfRangeException.ThrowIfLessThan(value, _minimumDecimalDigits);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 28);
            if (value == _maximumDecimalDigits) { return; }
            CheckPrecision(Minimum, Maximum, value);
            _maximumDecimalDigits = value;
            SetValue(_value, _declaredValue);
        }
    }

    /// <summary>Gets or sets the positive change made by one step.</summary>
    public decimal Step
    {
        get => _step ?? 1;
        set
        {
            VerifyMutable();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _step = value;
            NotifyDesignRangeChanged();
        }
    }

    /// <summary>Gets or sets the committed numeric value, limited by Minimum and Maximum.</summary>
    public decimal Value
    {
        get => _value;
        set => AssignValue(value, beginDraft: false);
    }

    decimal ICellEditor<decimal>.Value { get => Value; set => AssignValue(value, beginDraft: true); }

    /// <summary>Gets or sets the culture used to parse and display the number.</summary>
    public CultureInfo Culture
    {
        get => _culture ?? CultureInfo.CurrentCulture;
        set
        {
            VerifyMutable();
            ArgumentNullException.ThrowIfNull(value);
            _culture = value;
            FormatValue();
            NotifyDesignRangeChanged();
        }
    }

    /// <summary>Restores step one.</summary>
    public void ResetStep()
    {
        VerifyMutable();
        _step = null;
        NotifyDesignRangeChanged();
    }

    /// <summary>Uses the current culture again.</summary>
    public void ResetCulture()
    {
        VerifyMutable();
        _culture = null;
        FormatValue();
        NotifyDesignRangeChanged();
    }

    /// <summary>Occurs after the typed value changes.</summary>
    public event UIHandler<EventArgs>? ValueChanged
    {
        add => _valueChanged.Add(value);
        remove => _valueChanged.Remove(value);
    }

    /// <summary>Handles a typed value change before public subscribers.</summary>
    protected virtual ValueTask OnValueChanged(EventArgs e) => default;

    internal override float TrailingInset => 18 + EffectiveTheme.Metrics.IconGap;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        var (up, down) = ReadSpinnerSlots(size, FieldBounds);
        _up.ArrangeExact(up);
        _down.ArrangeExact(down);
    }

    internal override bool HasStockResizeAdornments => GetType() == typeof(NumericBox) &&
        CompositionIfAny?.Parts.Count == 10 && Children is [var up, var down] && up == _up && down == _down &&
        _up.HasStockResizePaint && _down.HasStockResizePaint;

    internal override (FieldAdornment First, FieldAdornment Second) ReadResizeAdornments(SizeF size, RectangleF field)
    {
        var (up, down) = ReadSpinnerSlots(size, field);
        return (new(_up, up), new(_down, down));
    }

    private static (RectangleF Up, RectangleF Down) ReadSpinnerSlots(SizeF size, RectangleF field)
    {
        const float width = 18;
        float x = Math.Max(0, size.Width - width);
        float half = field.Height / 2;
        return (new(x, 0, width, half), new(x, half, width, Math.Max(0, field.Height - half)));
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (HasKeyboardFocus && e.Modifiers == KeyModifiers.None && !ReadOnly)
        {
            switch (e.Key)
            {
                case Key.Up or Key.Down:
                    // One clock across platforms, including hosts that do not generate repeat key events.
                    if (!e.IsRepeat)
                    {
                        StopRepeating();
                        (e.Key == Key.Up ? _up : _down).BeginKey();
                    }
                    break;
                case Key.PageUp: MoveBy(10); break;
                case Key.PageDown: MoveBy(-10); break;
                case Key.Enter or Key.NumpadEnter when _stepDraft is null && _draft == FieldDraft.Standalone:
                    CommitStandalone();
                    break;
                default: return base.OnKeyDown(e);
            }
            e.Handled = true;
        }
        return base.OnKeyDown(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Up) { _up.EndKey(); }
        if (e.Key == Key.Down) { _down.EndKey(); }
        return base.OnKeyUp(e);
    }

    internal override void CancelKeyPress()
    {
        StopRepeating();
        base.CancelKeyPress();
    }

    private void StopRepeating()
    {
        _up.Stop();
        _down.Stop();
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (HasKeyboardFocus && !ReadOnly && !e.IsInertial && e.Unit != WheelUnit.Pages && e.DeltaY != 0)
        {
            MoveBy(e.DeltaY < 0 ? 1 : -1);
            e.Consume(e.DeltaX, 0);
        }
        return base.OnWheel(e);
    }

    internal override void FocusLeft()
    {
        if (_stepDraft is null && !IsDisposingOrDisposed && !ReadOnly && _draft == FieldDraft.Standalone) { CommitStandalone(); }
        base.FocusLeft();
    }

    ValueTask<Result<decimal, Exception>> ICellEditor<decimal>.CommitAsync(CancellationToken cancellationToken)
    {
        VerifyMutable();
        if (_draft == FieldDraft.Cancelled || cancellationToken.IsCancellationRequested)
        {
            return new(new Result<decimal, Exception>(new OperationCanceledException(cancellationToken)));
        }
        if (!TryValue(out decimal value))
        {
            return new(new Result<decimal, Exception>(new FormatException("The draft is not a valid number.")));
        }
        decimal accepted = SetValue(value, declared: true);
        return new(new Result<decimal, Exception>(accepted));
    }

    void ICellEditor<decimal>.Cancel()
    {
        VerifyMutable();
        _draft = FieldDraft.Cancelled;
        FormatValue();
    }

    private bool TryValue(out decimal value) => SoloFormat.TryParseNumber(Text, out value, _culture);

    private void CommitStandalone()
    {
        if (TryValue(out decimal value)) { SetValue(value, _declaredValue); }
        else { FormatValue(); }
    }

    internal void SetDesignValue(decimal value, bool declared) => SetValue(value, declared);

    private void AssignValue(decimal value, bool beginDraft)
    {
        VerifyMutable();
        if (IsBusy) { throw new InvalidOperationException("A pending draft cannot be replaced."); }
        if (beginDraft) { _draft = FieldDraft.Editing; }
        else if (_draft == FieldDraft.Cancelled) { _draft = FieldDraft.Standalone; }
        SetValue(value, declared: true);
    }

    private void MoveBy(int steps)
    {
        if (ReadOnly || _draft == FieldDraft.Cancelled) { return; }
        if (_stepDraft is { } step) { step(this, steps); return; }
        decimal from = TryValue(out decimal draft) ? Normalize(draft) : _value;
        decimal next;
        try { next = from + (Step * steps); }
        catch (OverflowException) { next = steps > 0 ? Maximum : Minimum; }
        if (_draft == FieldDraft.Editing) { FormatNumber(Normalize(next)); }
        else { SetValue(next, _declaredValue); }
    }

    private decimal SetValue(decimal requested, bool declared)
    {
        VerifyMutable();
        decimal value = Normalize(requested);
        _declaredValue = declared;
        bool changed = value != _value;
        _value = value;
        if (changed) { _valueRevision++; }
        int revision = _valueRevision;
        CleanupFailures failures = default;
        failures.Capture(this, static box => box.FormatValue());
        if (changed && revision == _valueRevision && !IsDisposingOrDisposed)
        {
            failures.Capture(_valueChanged, static changedEvent => changedEvent.Raise(EventArgs.Empty));
        }
        failures.Capture(this, static box => box.NotifyDesignRangeChanged());
        failures.ThrowIfAny();
        return value;
    }

    private void SetMinimum(decimal? value)
    {
        VerifyMutable();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value ?? decimal.MinValue, Maximum);
        CheckPrecision(value ?? decimal.MinValue, Maximum, MaximumDecimalDigits);
        _minimum = value;
        SetValue(_value, _declaredValue);
    }

    private void SetMaximum(decimal? value)
    {
        VerifyMutable();
        ArgumentOutOfRangeException.ThrowIfLessThan(value ?? decimal.MaxValue, Minimum);
        CheckPrecision(Minimum, value ?? decimal.MaxValue, MaximumDecimalDigits);
        _maximum = value;
        SetValue(_value, _declaredValue);
    }

    private void FormatValue() => FormatNumber(Value);

    private static void CheckPrecision(decimal lower, decimal upper, int digits)
    {
        if (decimal.Round(lower, digits, MidpointRounding.ToPositiveInfinity)
            > decimal.Round(upper, digits, MidpointRounding.ToNegativeInfinity))
        {
            throw new ArgumentOutOfRangeException(nameof(digits), "The range has no value at that precision.");
        }
    }

    private decimal Normalize(decimal value)
    {
        int digits = _maximumDecimalDigits;
        return Math.Clamp(decimal.Round(value, digits, MidpointRounding.AwayFromZero),
            decimal.Round(Minimum, digits, MidpointRounding.ToPositiveInfinity),
            decimal.Round(Maximum, digits, MidpointRounding.ToNegativeInfinity));
    }

    private void FormatNumber(decimal number) =>
        Document.Replace(0, Document.Length, SoloFormat.FieldNumber(number, _minimumDecimalDigits, _culture));

    private static string WriteDecimal(DesignWriteContext context, decimal value) => value.ToString(CultureInfo.InvariantCulture) + "m";
    private bool ReadMinimum(out decimal value) { value = Minimum; return _minimum.HasValue; }
    private bool ReadMaximum(out decimal value) { value = Maximum; return _maximum.HasValue; }
    private bool ReadStep(out decimal value) { value = Step; return _step.HasValue; }
    private bool ReadValue(out decimal value) { value = Value; return _declaredValue; }
    private bool ReadCulture(out CultureInfo value) { value = Culture; return _culture is not null; }
    private void NotifyDesignRangeChanged() => Window?.ActiveDesignSurface?.NumericRangeChanged?.Invoke(this);
    private ValueTask DeliverValueChanged(object sender, EventArgs args) => OnValueChanged(args);

    private Visuals.RectangleFills ResolveSpinnerRule(in RectangleF bounds, in PaintContext context) =>
        SpinnerRule(FieldBounds, context);

    internal static void PaintResizeRule(in PaintContext context, RectangleF field) =>
        SpinnerRule(field, context).Paint(context.Canvas);

    private static Visuals.RectangleFills SpinnerRule(RectangleF field, in PaintContext context)
    {
        float width = context.Theme.Metrics.BorderWidth;
        var line = new RectangleF(Math.Max(0, field.Right - 18 - width), field.Top, width, field.Height);
        return new(new(line, context.StateColor(context.Theme.Input)));
    }

    private sealed class Spinner : FieldIcon
    {
        private readonly NumericBox _owner;
        private readonly int _direction;
        private readonly UITimer _repeat;
        private bool _repeated;
        private long _touchRepeat;
        private bool _keyHeld;

        internal void BeginKey()
        {
            Start(key: true);
            StepOnce();
        }

        internal void EndKey()
        {
            if (_keyHeld) { Stop(); }
        }

        private void Start(bool key)
        {
            _keyHeld = key;
            _repeated = false;
            _repeat.Interval = TimeSpan.FromMilliseconds(400);
            _repeat.Start();
        }

        internal void Stop()
        {
            _repeat.Stop();
            _keyHeld = false;
            _touchRepeat = 0;
        }

        internal Spinner(NumericBox owner, int direction) : base(direction > 0 ? "chevron-up" : "chevron-down", Click)
        {
            _owner = owner;
            _direction = direction;
            _repeat = new(this);
            _repeat.Tick += Repeat;
        }

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button == PointerButton.Left && !_owner.ReadOnly)
            {
                _owner.StopRepeating();
                Start(key: false);
            }
            return default;
        }

        internal override void CaptureEnded()
        {
            if (!_keyHeld && _touchRepeat == 0) { Stop(); }
        }

        protected override TouchGestures SupportedTouchGestures => _owner.ReadOnly ? TouchGestures.None : TouchGestures.Hold;

        protected override void OnTouchGesture(in TouchGesture gesture)
        {
            if (gesture is { Kind: TouchGestures.Tap, Phase: TouchGesturePhase.Started } && _touchRepeat == 0)
            {
                _repeated = false;
            }
            if (gesture.Kind != TouchGestures.Hold) { return; }
            if (gesture.Phase == TouchGesturePhase.Started && _touchRepeat == 0 && !_owner.ReadOnly && !_repeat.IsRunning)
            {
                _owner.StopRepeating();
                _touchRepeat = gesture.ContactId;
                _repeated = true;
                _repeat.Interval = TimeSpan.FromMilliseconds(50);
                _repeat.Start();
                StepOnce();
            }
            if (_touchRepeat == gesture.ContactId && gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)
            {
                Stop();
            }
        }

        private static ValueTask Click(object sender, ActivationEventArgs args)
        {
            if (sender is Spinner spinner && !spinner._repeated) { spinner._owner.MoveBy(spinner._direction); }
            return default;
        }

        private ValueTask Repeat(object sender, EventArgs e)
        {
            if (!_repeated)
            {
                _repeated = true;
                _repeat.Interval = TimeSpan.FromMilliseconds(50);
            }
            StepOnce();
            return default;
        }

        private void StepOnce()
        {
            if (!CanTakeInput || _owner.ReadOnly || _owner._draft == FieldDraft.Cancelled ||
                (_keyHeld && !_owner.HasKeyboardFocus))
            {
                Stop();
                return;
            }
            _owner.MoveBy(_direction);
            if (_owner._stepDraft is null && _owner.TryValue(out decimal value) &&
                (_direction > 0 ? value >= _owner.Maximum : value <= _owner.Minimum))
            {
                Stop();
            }
        }
    }
}

