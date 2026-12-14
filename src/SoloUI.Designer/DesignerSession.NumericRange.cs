using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _numericMinimum = NumericMember(nameof(NumericBox.Minimum));
    private static readonly DesignMember _numericMaximum = NumericMember(nameof(NumericBox.Maximum));
    private static readonly DesignMember _numericValue = NumericMember(nameof(NumericBox.Value));
    private static readonly DesignMember _numericStep = NumericMember(nameof(NumericBox.Step));
    private static readonly DesignMember _numericCulture = NumericMember(nameof(NumericBox.Culture));
    private readonly List<NumericRangeRow> _numericRangeRows = [];
    private UITimer? _numericFormatWatch;

    private static DesignMember NumericMember(string name) =>
        NumericBox.DesignInfo.Members.Single(member => member.Name == name);

    private bool TryAddNumericRangeRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not NumericBox box || NumericFieldFor(member) is not { } field) { return false; }
        try
        {
            bool stock = field == NumericField.Culture ? _catalog.UsesStockCultureEditor : _catalog.UsesStockDecimalEditor;
            var registered = stock ? null : _catalog.CreateEditor(entry.ValueType, entry.Read(box), false);
            _numericRangeRows.Add(new(this, box, field, registered, section));
            UpdateNumericFormatWatch(box);
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
        return true;
    }

    private static NumericField? NumericFieldFor(DesignMember member)
    {
        if (ReferenceEquals(member, _numericMinimum)) { return NumericField.Minimum; }
        if (ReferenceEquals(member, _numericMaximum)) { return NumericField.Maximum; }
        if (ReferenceEquals(member, _numericValue)) { return NumericField.Value; }
        if (ReferenceEquals(member, _numericStep)) { return NumericField.Step; }
        return ReferenceEquals(member, _numericCulture) ? NumericField.Culture : null;
    }

    private static DesignMember NumericMemberFor(NumericField field) => field switch
    {
        NumericField.Minimum => _numericMinimum,
        NumericField.Maximum => _numericMaximum,
        NumericField.Step => _numericStep,
        NumericField.Culture => _numericCulture,
        _ => _numericValue,
    };

    private void OnInspectorNumericRangeChanged(NumericBox box)
    {
        foreach (var row in _numericRangeRows) { row.RefreshOwner(box); }
        if (ReferenceEquals(Selection, box) && _numericRangeRows.Count != 0) { UpdateNumericFormatWatch(box); }
    }

    private void UpdateNumericFormatWatch(NumericBox box)
    {
        if (!_numericRangeRows.Any(static row => row.HasStockEditor))
        {
            _numericFormatWatch?.Stop();
            return;
        }
        if (box.Culture is { IsReadOnly: true, NumberFormat.IsReadOnly: true })
        {
            _numericFormatWatch?.Stop();
            return;
        }
        // A mutable NumberFormatInfo can change without invoking any control setter.
        if (_numericFormatWatch is null)
        {
            _numericFormatWatch = new UITimer(_companion);
            _numericFormatWatch.Tick += (_, _) => ObserveMutableNumericFormat();
        }
        _numericFormatWatch.Start();
    }

    private ValueTask ObserveMutableNumericFormat()
    {
        if (Selection is not NumericBox box || _numericRangeRows.Count == 0 ||
            !_numericRangeRows[0].CanObserveFormat(box))
        {
            _numericFormatWatch?.Stop();
            return default;
        }
        var format = ReadNumericFormat(box);
        foreach (var row in _numericRangeRows) { row.RefreshFormat(format); }
        UpdateNumericFormatWatch(box);
        return default;
    }

    private static NumericFormat ReadNumericFormat(NumericBox box)
    {
        return ReadNumericFormat(box.Culture);
    }

    private static NumericFormat ReadNumericFormat(CultureInfo culture)
    {
        var format = culture.NumberFormat;
        return new(culture, format.NumberDecimalSeparator, format.PositiveSign, format.NegativeSign);
    }

    private NumericRangeState ReadNumericRange(NumericBox box)
    {
        var live = new NumericRange(ReadDeclared(NumericField.Minimum), ReadDeclared(NumericField.Maximum),
            ReadDeclared(NumericField.Value));
        var saved = new NumericRange(Saved(NumericField.Minimum), Saved(NumericField.Maximum), Saved(NumericField.Value));
        var culture = ReadNumericCulture(box);
        return new(new(live, culture.Value, culture.Text), saved, culture.Format, ReadNumericStep(box), culture);

        decimal? ReadDeclared(NumericField field) => ((IDesignValue)NumericMemberFor(field)).TryReadDeclared(box, out var value)
            ? (decimal?)value : null;

        decimal? Saved(NumericField field) => _document.Declaration(box, NumericMemberFor(field))?.Value as decimal?;
    }

    private bool IsCurrentNumericOwner(NumericBox box, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        box.Attachment == attachment && !box.IsDisposingOrDisposed && IsLiveAuthoringOwner(box);

    private bool EditNumericRange(NumericBox box, NumericField field, decimal? request, int attachment, Func<bool> isCurrent,
        Action<string> showError)
    {
        try
        {
            var before = ReadNumericRange(box);
            var after = PlanNumericRangeEdit(before, field, request);
            if (!SameNumericState(before, after))
            {
                PublishNumericRange(box, field, attachment, before, after, isCurrent);
                if (!isCurrent()) { return false; }
                RecordEdit(session => session.PublishNumericRange(box, field, attachment, after, before),
                    session => session.PublishNumericRange(box, field, attachment, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (isCurrent()) { showError(failure.Message); }
            return false;
        }
    }

    private static NumericRangeState PlanNumericRangeEdit(NumericRangeState before, NumericField field, decimal? request)
    {
        var live = before.Live.Declarations.With(field, request);
        var saved = before.Saved.With(field, request);
        ValidateNumericRanges(live, saved);

        decimal value;
        if (field == NumericField.Value)
        {
            if (request is decimal proposed && (!live.Contains(proposed) || !saved.Contains(proposed)))
            {
                throw new ArgumentException("Enter a value within both the live and saved limits.");
            }
            value = live.Clamp(request ?? 0);
        }
        else
        {
            value = live.Clamp(before.Live.Value);
            live = live with { Value = live.Value.HasValue ? value : null };
            if (saved.Value is decimal authored) { saved = saved with { Value = saved.Clamp(authored) }; }
        }

        string text = SameRange(live, before.Live.Declarations) && SameDecimal(value, before.Live.Value)
            ? before.Live.Text : before.Format.Display(value);
        return before with { Live = new(live, value, text), Saved = saved };
    }

    private void PublishNumericRange(NumericBox box, NumericField field, int attachment, NumericRangeState expected,
        NumericRangeState desired, Func<bool>? isCurrent = null)
    {
        VerifyNumericState(box, attachment, expected, isCurrent);
        ValidateNumericRanges(desired.Live.Declarations, desired.Saved);
        if (desired.Saved.Value is decimal saved && !desired.Saved.Contains(saved))
        {
            throw new StaleHistoryException("The saved value is outside its saved limits.");
        }

        var live = expected.Live;
        var next = desired.Live;
        if (field != NumericField.Value && !SameDecimal(live.Declarations.Read(field), next.Declarations.Read(field)))
        {
            var member = (IDesignValue)NumericMemberFor(field);
            var bound = next.Declarations.Read(field);
            var intermediate = live.Declarations.With(field, bound);
            decimal value = intermediate.Clamp(live.Value);
            intermediate = intermediate with { Value = live.Declarations.Value.HasValue ? value : null };
            if (bound.HasValue) { member.SetValue(box, bound.GetValueOrDefault()); }
            else { member.Reset(box); }
            live = new(intermediate, value, expected.Format.Display(value));
            VerifyNumericState(box, attachment, expected with { Live = live }, isCurrent);
        }

        if (!SameDecimal(live.Value, next.Value) || live.Declarations.Value.HasValue != next.Declarations.Value.HasValue)
        {
            box.SetDesignValue(next.Value, next.Declarations.Value.HasValue);
            live = new(next.Declarations, next.Value, expected.Format.Display(next.Value));
            VerifyNumericState(box, attachment, expected with { Live = live }, isCurrent);
        }
        if (live.Text != next.Text)
        {
            box.Document.Replace(0, box.Document.Length, next.Text);
            VerifyNumericState(box, attachment, expected with { Live = next }, isCurrent);
        }

        ReadOnlySpan<NumericField> rangeFields = [NumericField.Minimum, NumericField.Maximum, NumericField.Value];
        foreach (var savedField in rangeFields)
        {
            var member = NumericMemberFor(savedField);
            var value = desired.Saved.Read(savedField);
            _document.Restore(box, member, value is decimal number ? new(box, member, number) : null);
        }
        OnInspectorNumericRangeChanged(box);
    }

    private void VerifyNumericState(NumericBox box, int attachment, NumericRangeState expected, Func<bool>? isCurrent)
    {
        if (!IsCurrentNumericOwner(box, attachment) || isCurrent?.Invoke() == false)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        if (!SameNumericState(ReadNumericRange(box), expected))
        {
            throw new StaleHistoryException("The numeric range, value or text changed outside the edit.");
        }
    }

    private static void ValidateNumericRanges(NumericRange live, NumericRange saved)
    {
        if (live.Lower > live.Upper) { throw new StaleHistoryException("Minimum cannot exceed the live Maximum."); }
        if (saved.Lower > saved.Upper) { throw new StaleHistoryException("Minimum cannot exceed the saved Maximum."); }
    }

    private static bool SameNumericState(NumericRangeState left, NumericRangeState right) =>
        ReferenceEquals(left.Format.Culture, right.Format.Culture) && left.Format == right.Format &&
        SameRange(left.Live.Declarations, right.Live.Declarations) && SameDecimal(left.Live.Value, right.Live.Value) &&
        left.Live.Text == right.Live.Text && SameRange(left.Saved, right.Saved);

    private static bool SameRange(NumericRange left, NumericRange right) => SameDecimal(left.Minimum, right.Minimum) &&
        SameDecimal(left.Maximum, right.Maximum) && SameDecimal(left.Value, right.Value);

    private static bool SameDecimal(decimal? left, decimal? right)
    {
        if (left != right) { return false; }
        if (left is not decimal lhs || right is not decimal rhs) { return true; }
        Span<int> lhsBits = stackalloc int[4];
        Span<int> rhsBits = stackalloc int[4];
        _ = decimal.GetBits(lhs, lhsBits);
        _ = decimal.GetBits(rhs, rhsBits);
        return lhsBits.SequenceEqual(rhsBits);
    }

    private enum NumericField { Minimum, Maximum, Value, Step, Culture }

    private readonly record struct NumericRange(decimal? Minimum, decimal? Maximum, decimal? Value)
    {
        internal decimal Lower => Minimum ?? decimal.MinValue;
        internal decimal Upper => Maximum ?? decimal.MaxValue;
        internal decimal Clamp(decimal value) => Math.Clamp(value, Lower, Upper);
        internal bool Contains(decimal value) => value >= Lower && value <= Upper;
        internal decimal? Read(NumericField field) => field switch
        {
            NumericField.Minimum => Minimum,
            NumericField.Maximum => Maximum,
            _ => Value,
        };

        internal NumericRange With(NumericField field, decimal? value) => field switch
        {
            NumericField.Minimum => this with { Minimum = value },
            NumericField.Maximum => this with { Maximum = value },
            _ => this with { Value = value },
        };
    }

    private readonly record struct NumericLive(NumericRange Declarations, decimal Value, string Text);
    private readonly record struct NumericRangeState(NumericLive Live, NumericRange Saved, NumericFormat Format,
        NumericStepState Step, NumericCultureState Culture);

    private readonly record struct NumericFormat(CultureInfo Culture, string DecimalPoint, string PositiveSign, string NegativeSign)
    {
        internal string Display(decimal value) => value.ToString(Culture);
    }
}
