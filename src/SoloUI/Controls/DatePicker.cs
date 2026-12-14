// Design: DatePicker.
// Look: TextBox field with the date in tabular figures and a SmallIconSize calendar icon MutedForeground at
//   FieldPadding from the end. Calendar popup: Popup look with FieldPadding; a header with the month and year and
//   Ghost chevron-left and chevron-right buttons; weekday names SmallFont MutedForeground; a 7 column grid of
//   ControlHeight square day cells. Today has a 1 px Ring border, the chosen day Primary fill with PrimaryForeground,
//   days of other months MutedForeground, hovered day the hover mix. SPECIFICATION.md wins on any conflict; sizes are
//   logical units, colours are theme roles.
// Behaviour: Left and Right move between date parts, Up and Down change the focused part, digits type into it.
//   Alt+Down or the icon opens the calendar; arrows move days, PageUp and PageDown months, Enter chooses, Escape
//   closes. Order of parts and first day of week come from CultureInfo.

using System.Drawing;
using System.Globalization;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>A localized date field with a keyboard-operated calendar popup.</summary>
public partial class DatePicker : TextField, ICellEditor<ContinuousDateOnly>
{
    private readonly ValueChangeEvent<EventArgs> _valueChanged;
    private readonly FieldIcon _openCalendar;
    private ContinuousDateOnly _value;
    private CultureInfo? _culture;
    private CivilDateFormat? _format;
    private CultureInfo? _formattedCulture;
    private DateCalendar? _calendarMode;
    private bool _declaredValue;
    private bool _openingCalendar;
    private long? _retainedInvalidRevision;
    private FieldDraft _draft;
    private int _valueRevision;
    private Popup? _popup;
    private CalendarView? _calendar;
    private (long Revision, TextPosition Anchor, TextPosition Active)? _popupSelection;

    /// <summary>Creates a date field initialized to today's local date.</summary>
    public DatePicker() : base(new TextDocument(), multiline: false)
    {
        _value = Today;
        _valueChanged = new(this, DeliverValueChanged);
        _openCalendar = new("calendar", OpenCalendar);
        Entry.TabularDigits = true;
        Editing.CommitText = CommitDigits;
        AddPart(_openCalendar, above: true);
        FormatValue();
    }

    /// <summary>Gets the date, culture and value notification metadata.</summary>
    public static new DesignTable<DatePicker> DesignInfo { get; } =
        DesignTable.Extend<DatePicker>(TextField.DesignInfo, static () => new DatePicker())
            .Value(nameof(Value), static field => field.Value, static (field, value) => field.Value = value,
                static (DatePicker field, out ContinuousDateOnly value) => field.ReadValue(out value),
                static field => field.SetValue(Today, false),
                static (_, value) => FormattableString.Invariant($"new global::SoloUI.ContinuousDateOnly({value.DayNumber}L)"))
            .Value(nameof(CalendarMode), static field => field.CalendarMode, static (field, value) => field.CalendarMode = value,
                static (DatePicker field, out DateCalendar value) => (value = field.CalendarMode) == field._calendarMode,
                static field => field.ResetCalendarMode(), static (_, value) => $"global::SoloUI.DateCalendar.{value}")
            .Value(nameof(Culture), static field => field.Culture, static (field, value) => field.Culture = value,
                static (DatePicker field, out CultureInfo value) => field.ReadCulture(out value), static field => field.ResetCulture(),
                FieldCulture.Write)
            .Event<EventArgs>(nameof(ValueChanged), static (field, handler) => field.ValueChanged += handler,
                static (field, handler) => field.ValueChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the last committed date.</summary>
    public ContinuousDateOnly Value
    {
        get => _value;
        set => AssignValue(value, beginDraft: false);
    }

    ContinuousDateOnly ICellEditor<ContinuousDateOnly>.Value { get => Value; set => AssignValue(value, beginDraft: true); }

    /// <summary>Gets or sets the calendar used to display and interpret the civil date. The default is historical Gregorian.</summary>
    public DateCalendar CalendarMode
    {
        get => _calendarMode ?? DateCalendar.HistoricalGregorian;
        set
        {
            if (value is < DateCalendar.ProlepticGregorian or > DateCalendar.HistoricalGregorian)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            ChangePresentation(_culture, value);
        }
    }

    /// <summary>Restores the default historical Gregorian calendar.</summary>
    public void ResetCalendarMode() => ChangePresentation(_culture, null);

    /// <summary>Gets or sets the culture used for date formatting, parsing and the calendar.</summary>
    public CultureInfo Culture
    {
        get => _culture ?? CultureInfo.CurrentCulture;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            ChangePresentation(value, _calendarMode);
        }
    }

    /// <summary>Uses the current application culture again.</summary>
    public void ResetCulture() => ChangePresentation(null, _calendarMode);

    /// <summary>Occurs after the typed date changes.</summary>
    public event UIHandler<EventArgs>? ValueChanged
    {
        add => _valueChanged.Add(value);
        remove => _valueChanged.Remove(value);
    }

    /// <summary>Handles a committed date before public subscribers.</summary>
    protected virtual ValueTask OnValueChanged(EventArgs e) => default;

    internal override float TrailingInset => EffectiveTheme.Metrics.SmallIconSize + EffectiveTheme.Metrics.IconGap;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        _openCalendar.ArrangeExact(ReadCalendarSlot(size, FieldBounds));
    }

    private RectangleF ReadCalendarSlot(SizeF size, RectangleF field)
    {
        float side = EffectiveTheme.Metrics.SmallIconSize;
        return new(Math.Max(0, size.Width - Padding.Right - side), (field.Height - side) / 2, side, side);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (!ReadOnly && HasKeyboardFocus)
        {
            if (e.Modifiers == KeyModifiers.Alt && e.Key == Key.Down)
            {
                e.Handled = true;
                return OpenCalendar(e.Invocation);
            }
            if (e.Modifiers == KeyModifiers.None && TryHandlePart(e.Key)) { e.Handled = true; }
        }
        return base.OnKeyDown(e);
    }

    internal override void FocusLeft()
    {
        if (!IsDisposingOrDisposed && !ReadOnly && _draft == FieldDraft.Standalone
            && !(_openingCalendar && Surface?.FocusedControl is null))
        {
            if (TryReadDraft(out var day)) { SetValue(day, _declaredValue); }
        }
        base.FocusLeft();
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        CleanupFailures failures = default;
        if (_popup is { } popup) { failures.Add(window.Popups.RemoveCapturing(popup, out _)); }
        failures.Capture((this, window), static state => state.Item1.DetachBase(state.window));
        failures.ThrowIfAny();
    }

    private void DetachBase(Window window) => base.OnDetached(window);

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && _popup is { } popup)
            {
                _popup = null;
                _calendar = null;
                popup.Dispose();
            }
        }
        finally { base.Dispose(disposing); }
    }

    ValueTask<Result<ContinuousDateOnly, Exception>> ICellEditor<ContinuousDateOnly>.CommitAsync(CancellationToken cancellationToken)
    {
        VerifyMutable();
        if (_draft == FieldDraft.Cancelled || cancellationToken.IsCancellationRequested)
        {
            return new(new Result<ContinuousDateOnly, Exception>(new OperationCanceledException(cancellationToken)));
        }
        var parsed = ParseDraft();
        if (!parsed.TryGetValue(out var date)) { return new(parsed); }
        SetValue(date, true);
        return new(parsed);
    }

    void ICellEditor<ContinuousDateOnly>.Cancel()
    {
        VerifyMutable();
        _draft = FieldDraft.Cancelled;
        FormatValue();
        _popup?.Close();
    }

    private static ContinuousDateOnly Today =>
        OperatingSystem.IsBrowser() && Platform.Browser.BrowserInterop.Current is not null
            ? new(Platform.Browser.BrowserInterop.LocalDay()) : ContinuousDateOnly.FromDateTime(DateTime.Today);

    private bool TryHandlePart(Key key)
    {
        if (key is Key.Enter or Key.NumpadEnter)
        {
            if (_draft != FieldDraft.Standalone) { return false; }
            if (ParseDraft().TryGetValue(out var day)) { SetValue(day, _declaredValue); }
            return true;
        }
        if (key == Key.Escape && _draft == FieldDraft.Standalone && Text != Format.Format(Value.GetComponents(CalendarMode)))
        {
            FormatValue();
            return true;
        }
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down)) { return false; }
        Span<DatePart> parts = stackalloc DatePart[3];
        int count = Format.ReadParts(Text, parts);
        if (count == 0) { return false; }
        parts = parts[..count];
        int index = PartAt(parts, Editing.CaretOffset);
        _digits = default;
        if (key is Key.Left or Key.Right)
        {
            index = Math.Clamp(index + (key == Key.Left ? -1 : 1), 0, count - 1);
        }
        else
        {
            int direction = key == Key.Up ? 1 : -1;
            if (!ParseDraft().TryGetValue(out var current))
            {
                Editing.SelectRange(parts[index].Start, parts[index].Length);
                return true;
            }
            if (parts[index].Kind == 'd') { PresentPickedDate(CivilDateMath.ClampDay((Int128)current.DayNumber + direction)); }
            else
            {
                var label = current.GetComponents(CalendarMode);
                int stride = parts[index].Kind == 'M' ? 1 : 12;
                var (year, month) = CivilDateMath.FromMonthIndex(CivilDateMath.MonthIndex(label) + direction * stride);
                PresentPickedDate(CivilDateMath.PickDay(year, month, label.Day, CalendarMode, direction > 0));
            }
            count = Format.ReadParts(Text, parts);
        }

        if (index < count) { Editing.SelectRange(parts[index].Start, parts[index].Length); }
        return true;
    }

    private void PresentPickedDate(ContinuousDateOnly date)
    {
        if (_draft == FieldDraft.Editing) { FormatDate(date); }
        else if (_draft == FieldDraft.Standalone) { SetValue(date, _declaredValue); }
    }

    private void AssignValue(ContinuousDateOnly value, bool beginDraft)
    {
        VerifyMutable();
        if (IsBusy) { throw new InvalidOperationException("A pending draft cannot be replaced."); }
        if (beginDraft) { _draft = FieldDraft.Editing; }
        else if (_draft == FieldDraft.Cancelled) { _draft = FieldDraft.Standalone; }
        SetValue(value, declared: true);
    }

    /// <summary>Interprets the current text in the selected calendar and culture without committing the date.</summary>
    public Result<ContinuousDateOnly, Exception> ParseDraft() => Format.Parse(Text, CalendarMode);

    private bool TryReadDraft(out ContinuousDateOnly date)
    {
        date = default;
        return _retainedInvalidRevision != Document.Revision && ParseDraft().TryGetValue(out date);
    }

    internal void AcceptInspectorDraft(ContinuousDateOnly value)
    {
        _draft = FieldDraft.Editing;
        SetValue(value, declared: true, preserveText: ParseDraft().TryGetValue(out var draft) && draft == value);
    }

    private void SetValue(ContinuousDateOnly value, bool declared, bool preserveText = false)
    {
        VerifyMutable();
        bool changed = value != _value;
        _value = value;
        _declaredValue = declared;
        if (changed) { _valueRevision++; }
        int revision = _valueRevision;
        CleanupFailures failures = default;
        if (!preserveText) { failures.Capture(this, static field => field.FormatValue()); }
        if (changed && revision == _valueRevision && !IsDisposingOrDisposed)
        {
            failures.Capture(_valueChanged, static changedEvent => changedEvent.Raise(EventArgs.Empty));
            if (revision == _valueRevision && !IsDisposingOrDisposed)
            {
                failures.Capture(this, static field => field.NotifyDesignDatePickerChanged());
            }
        }
        failures.ThrowIfAny();
    }

    private void ChangePresentation(CultureInfo? culture, DateCalendar? mode)
    {
        VerifyMutable();
        bool valid = TryReadDraft(out var oldDay);
        PresentationRevision++;
        _culture = culture;
        _calendarMode = mode;
        _format = null;
        _literalEntryGroup = 0;
        _digits = default;
        if (valid) { FormatDate(oldDay); }
        else { _retainedInvalidRevision = Document.Revision; }
        if (_popup?.IsOpen == true) { _calendar?.RefreshPresentation(); }
        NotifyDesignDatePickerChanged();
    }

    private void NotifyDesignDatePickerChanged() => Window?.ActiveDesignSurface?.DatePickerChanged?.Invoke(this);

    internal long PresentationRevision { get; private set; }
    internal bool HasOpenCalendar => _popup?.IsOpen == true;
    // The inspector distinguishes a new opening from a choice delivered by an existing popup.
    internal Func<bool, bool>? CalendarAdmission { get; set; }
    internal Action? CalendarDayPicked { get; set; }

    private void FormatValue() => FormatDate(Value);

    private CivilDateFormat Format
    {
        get
        {
            CultureInfo? culture = _culture ?? (SoloFormat.BrowserLocale ? null : CultureInfo.CurrentCulture);
            if (_format is null || !ReferenceEquals(_formattedCulture, culture))
            {
                _format = CivilDateFormat.For(_culture);
                _formattedCulture = culture;
            }
            return _format;
        }
    }

    private void FormatDate(ContinuousDateOnly date)
    {
        string text = Format.Format(date.GetComponents(CalendarMode));
        _retainedInvalidRevision = null;
        _literalEntryGroup = 0;
        _digits = default;
        if (text != Text) { Document.Replace(0, Document.Length, text); }
    }

    private ValueTask OpenCalendar(InvocationContext invocation)
    {
        if (ReadOnly || _draft == FieldDraft.Cancelled || Window is not { } window || Surface?.Host is not { } host) { return default; }
        if (host.IsRetiring) { return default; }
        var opener = new PopupOpener(_openCalendar);
        if (opener.TryToggle(invocation))
        {
            RestoreCalendarSelection();
            return default;
        }
        if (CalendarAdmission?.Invoke(false) == false) { return default; }
        if (_popup is null || _popup.IsDisposed)
        {
            _calendar = new(this);
            _popup = new Popup { Padding = Thickness.Zero };
            _popup.Controls.Add(_calendar);
        }
        if (_popup.OwnerWindow is null) { window.Popups.Add(_popup); }
        var calendar = _calendar ?? throw new InvalidOperationException("The popup has no calendar.");
        var member = Entry.SelectionMember;
        TextPosition caret = new(member, Editing.CaretOffset, TextAffinity.Forward);
        var range = Surface?.TextSelection.GetMemberRange(member) ?? (Anchor: caret, Active: caret);
        _popupSelection = (Document.Revision, range.Anchor, range.Active);
        calendar.Show(TryReadDraft(out var draft) ? draft : Value);
        _openingCalendar = true;
        try
        {
            var opened = _popup.OpenFrom(opener, this, invocation);
            if (!opened.IsSuccess)
            {
                return invocation.Kind == InvocationKind.Accessibility ? default
                    : host.Application.ReportBuiltInFailureAsync(this, opened.Error);
            }
            if (calendar.CanHoldFocus) { calendar.Focus(); }
        }
        finally { _openingCalendar = false; }
        return default;
    }

    private void DismissCalendar()
    {
        _popup?.Close();
        RestoreCalendarSelection();
    }

    private void RestoreCalendarSelection()
    {
        if (_popup?.IsOpen != true && _popupSelection is { } saved && saved.Revision == Document.Revision && Surface is { } surface
            && (surface.FocusedControl == this || surface.PendingFocus == this))
        {
            surface.TextSelection.Set(saved.Anchor, saved.Active);
        }
    }

    private void ChooseDay(ContinuousDateOnly day)
    {
        if (CalendarAdmission?.Invoke(true) == false)
        {
            DismissCalendar();
            return;
        }
        var showing = _popup;
        var host = showing?.OwnSurface?.Host;
        CleanupFailures failures = default;
        failures.Capture((this, day), static state => state.Item1.PresentPickedDate(state.day));
        if (showing is { IsOpen: true } && showing.OwnSurface?.Host == host)
        {
            failures.Capture(showing, static popup => popup.Close());
        }
        failures.ThrowIfAny();
        CalendarDayPicked?.Invoke();
    }

    private bool ReadValue(out ContinuousDateOnly value) { value = Value; return _declaredValue; }
    private bool ReadCulture(out CultureInfo value) { value = Culture; return _culture is not null; }
    private ValueTask DeliverValueChanged(object sender, EventArgs args) => OnValueChanged(args);

}

