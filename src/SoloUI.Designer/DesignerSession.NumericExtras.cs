using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private NumericStepState ReadNumericStep(NumericBox box) =>
        new(ReadNumericDeclaration(box, _numericStep) as decimal?, _document.Declaration(box, _numericStep)?.Value as decimal?);

    private NumericCultureState ReadNumericCulture(NumericBox box) =>
        new(ReadNumericDeclaration(box, _numericCulture) as CultureInfo, _document.Declaration(box, _numericCulture)?.Value as CultureInfo,
            ReadNumericFormat(box), box.Value, box.Text);

    private static object? ReadNumericDeclaration(NumericBox box, DesignMember member) =>
        ((IDesignValue)member).TryReadDeclared(box, out var value) ? value : null;

    private static bool SameNumericStep(NumericStepState left, NumericStepState right) =>
        SameDecimal(left.Live, right.Live) && SameDecimal(left.Saved, right.Saved);

    private static bool SameNumericCulture(NumericCultureState left, NumericCultureState right) =>
        ReferenceEquals(left.Live, right.Live) && ReferenceEquals(left.Saved, right.Saved) &&
        SameNumericFormat(left.Format, right.Format) && SameDecimal(left.Value, right.Value) && left.Text == right.Text;

    private static bool SameNumericFormat(NumericFormat left, NumericFormat right) =>
        ReferenceEquals(left.Culture, right.Culture) && left == right;

    private bool EditNumericExtra(NumericBox box, NumericField field, object? request, int attachment,
        Func<bool> isCurrent, Action<string> showError)
    {
        try
        {
            if (field == NumericField.Step) { EditNumericStep(box, (decimal?)request, attachment, isCurrent); }
            else { EditNumericCulture(box, (CultureInfo?)request, attachment, isCurrent); }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (isCurrent()) { showError(failure.Message); }
            return false;
        }
    }

    private void EditNumericStep(NumericBox box, decimal? request, int attachment, Func<bool> isCurrent)
    {
        var before = ReadNumericStep(box);
        var after = new NumericStepState(request, request);
        if (SameNumericStep(before, after)) { return; }
        PublishNumericStep(box, attachment, before, after, isCurrent);
        RecordEdit(session => session.PublishNumericStep(box, attachment, after, before),
            session => session.PublishNumericStep(box, attachment, before, after));
    }

    private void PublishNumericStep(NumericBox box, int attachment, NumericStepState expected, NumericStepState desired,
        Func<bool>? isCurrent = null)
    {
        VerifyStep(expected);
        if (desired.Live is <= 0 || desired.Saved is <= 0)
        {
            throw new StaleHistoryException("Step must be greater than zero.");
        }
        if (!SameDecimal(expected.Live, desired.Live))
        {
            if (desired.Live is decimal amount) { box.Step = amount; }
            else { box.ResetStep(); }
            VerifyStep(expected with { Live = desired.Live });
        }
        _document.Restore(box, _numericStep, desired.Saved is decimal value ? new(box, _numericStep, value) : null);
        OnInspectorNumericRangeChanged(box);

        void VerifyStep(NumericStepState state)
        {
            VerifyNumericExtraOwner(box, attachment, isCurrent);
            if (!SameNumericStep(ReadNumericStep(box), state))
            {
                throw new StaleHistoryException("Step changed outside this edit.");
            }
        }
    }

    private void EditNumericCulture(NumericBox box, CultureInfo? request, int attachment, Func<bool> isCurrent)
    {
        var before = ReadNumericCulture(box);
        var format = ReadNumericFormat(request ?? CultureInfo.CurrentCulture);
        string text = ReferenceEquals(before.Live, request) ? before.Text : format.Display(before.Value);
        var after = new NumericCultureState(request, request, format, before.Value, text);
        if (SameNumericCulture(before, after)) { return; }
        PublishNumericCulture(box, attachment, before, after, isCurrent);
        RecordEdit(session => session.PublishNumericCulture(box, attachment, after, before),
            session => session.PublishNumericCulture(box, attachment, before, after));
    }

    private void PublishNumericCulture(NumericBox box, int attachment, NumericCultureState expected,
        NumericCultureState desired, Func<bool>? isCurrent = null)
    {
        VerifyCulture(expected);
        if (desired.Saved is { } culture && !FieldCulture.IsNamed(culture) &&
            !_catalog.TryExternalResource(culture, out _) && !_document.IsIncluded(culture))
        {
            throw new StaleHistoryException("Register this custom formatter before saving it.");
        }
        if (!SameNumericFormat(ReadNumericFormat(desired.Live ?? CultureInfo.CurrentCulture), desired.Format))
        {
            throw new StaleHistoryException("The destination numeric format changed outside this edit.");
        }

        if (!ReferenceEquals(expected.Live, desired.Live))
        {
            if (desired.Live is { } live) { box.Culture = live; }
            else { box.ResetCulture(); }
            expected = expected with
            {
                Live = desired.Live,
                Format = desired.Format,
                Text = desired.Format.Display(expected.Value),
            };
            VerifyCulture(expected);
        }
        if (expected.Text != desired.Text)
        {
            box.Document.Replace(0, box.Document.Length, desired.Text);
            VerifyCulture(expected with { Text = desired.Text });
        }
        _document.Restore(box, _numericCulture, desired.Saved is { } saved ? new(box, _numericCulture, saved) : null);
        OnInspectorNumericRangeChanged(box);

        void VerifyCulture(NumericCultureState state)
        {
            VerifyNumericExtraOwner(box, attachment, isCurrent);
            if (!SameNumericCulture(ReadNumericCulture(box), state))
            {
                throw new StaleHistoryException("The formatter, value or text changed outside this edit.");
            }
        }
    }

    private void VerifyNumericExtraOwner(NumericBox box, int attachment, Func<bool>? isCurrent)
    {
        if (!IsCurrentNumericOwner(box, attachment) || isCurrent?.Invoke() == false)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
    }

    private readonly record struct NumericStepState(decimal? Live, decimal? Saved);
    private readonly record struct NumericCultureState(
        CultureInfo? Live, CultureInfo? Saved, NumericFormat Format, decimal Value, string Text);
}
