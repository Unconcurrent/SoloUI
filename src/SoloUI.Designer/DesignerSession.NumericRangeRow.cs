using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class NumericRangeRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly NumericBox _owner;
        private readonly NumericField _field;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly PropertyEditor? _registered;
        private readonly TextField? _stock;
        private readonly InspectorValueMode _mode;
        private readonly Label _declarations = new() { Wrapping = TextWrapping.Wrap };
        private readonly Label _format = new();
        private NumericRangeState _observed;
        private string _accepted = string.Empty;
        private long _acceptedRevision;
        private long? _staleDraft;
        private long? _oldFormatDraft;
        private int _observedRevision;
        private int _request;

        internal NumericRangeRow(DesignerSession session, NumericBox owner, NumericField field, PropertyEditor? registered,
            StackPanel section)
        {
            _session = session;
            _owner = owner;
            _field = field;
            _section = section;
            _attachment = owner.Attachment;
            _registered = registered;
            if (registered is null) { _stock = field == NumericField.Culture ? new TextBox() : new NumericBox(Step); }
            var editor = registered?.Control ?? _stock!;
            if (_stock is { } stock) { session.TrackInspectorDraft(stock, () => HasStockDraft(stock), Apply); }
            string name = field.ToString();
            editor.Name = "Property" + name;
            _declarations.Name = "NumericDeclarations" + name;
            _format.Name = "NumericFormat" + name;
            _mode = new(name, "Default")
            {
                Change = inherit =>
                {
                    if (!inherit) { return Apply(); }
                    _request++;
                    if (CanEdit() && Commit(null) && _registered is not null)
                    {
                        _registered.ResetDraft(((IDesignValue)NumericMemberFor(_field)).Read(_owner));
                    }
                    return default;
                },
            };
            session.BindInspectorCompletion(editor, Apply, IsCurrent, Cancel);
            Controls.Add(new Label { Text = name });
            Controls.Add(_declarations);
            if (_stock is not null) { Controls.Add(_format); }
            Controls.Add(editor);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
            if (registered is not null) { session.TrackPropertyDraft(registered, Apply); }
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            AcceptCurrent();
            _registered?.ResetDraft(((IDesignValue)NumericMemberFor(_field)).Read(_owner));
            ShowError(string.Empty);
        }

        internal bool HasStockEditor => _stock is not null;
        private bool IsCurrent() => _session.IsInspectorControlCurrent(_owner, this, _section);

        private bool HasStockDraft(TextField stock) => _field == NumericField.Culture
            ? stock.Document.Revision != _acceptedRevision : stock.Text != _accepted;

        private bool CanEdit()
        {
            if (!IsCurrent()) { return false; }
            if (_session.IsCurrentNumericOwner(_owner, _attachment)) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        internal void RefreshOwner(NumericBox owner)
        {
            if (ReferenceEquals(owner, _owner) && IsCurrent()) { Refresh(); }
        }

        internal bool CanObserveFormat(NumericBox owner) => ReferenceEquals(owner, _owner) && IsCurrent() &&
            _session.IsCurrentNumericOwner(_owner, _attachment);

        internal void RefreshFormat(NumericFormat format)
        {
            if (!SameNumericFormat(format, _observed.Format)) { Refresh(); }
        }

        private void Refresh()
        {
            var current = _session.ReadNumericRange(_owner);
            if (MatchesEditorState(current, _observed)) { return; }
            _observedRevision++;
            if (_stock is { } stock && HasStockDraft(stock))
            {
                if (_field != NumericField.Culture && !SameNumericFormat(current.Format, _observed.Format))
                {
                    _oldFormatDraft = stock.Document.Revision;
                }
                _staleDraft = stock.Document.Revision;
                _observed = current;
                ShowState();
            }
            else { AcceptCurrent(); }
        }

        private bool MatchesEditorState(NumericRangeState left, NumericRangeState right) => _field switch
        {
            NumericField.Step => SameNumericStep(left.Step, right.Step) && SameNumericFormat(left.Format, right.Format),
            NumericField.Culture => SameNumericCulture(left.Culture, right.Culture),
            _ => SameNumericState(left, right),
        };

        private void AcceptCurrent(object? submitted = null)
        {
            _observed = _session.ReadNumericRange(_owner);
            _staleDraft = null;
            _oldFormatDraft = null;
            ShowState();
            if (_stock is not null)
            {
                object? request = _field switch
                {
                    NumericField.Culture => _observed.Culture.Live,
                    NumericField.Step => _observed.Step.Live,
                    _ => _observed.Live.Declarations.Read(_field),
                };
                string canonical = request is CultureInfo culture ? culture.Name : FormatDeclaration(request as decimal?);
                _accepted = InspectorDraftText.Accept(_stock, canonical, submitted is not null && Equals(submitted, request));
                _acceptedRevision = _stock.Document.Revision;
            }
        }

        private void ShowState()
        {
            _mode.Observe(((IDesignValue)NumericMemberFor(_field)).TryReadDeclared(_owner, out _));
            _format.Text = "Format: " + _observed.Format.Display(1.5m);
            if (_field == NumericField.Culture)
            {
                ShowCultureState();
                return;
            }
            if (_field == NumericField.Step)
            {
                var step = _observed.Step;
                _declarations.Text = Summarize(Describe(step.Live, 1), Describe(step.Saved, 1), SameDecimal(step.Live, step.Saved));
                return;
            }
            var live = _observed.Live;
            var saved = _observed.Saved;
            string current = Describe(live.Declarations.Read(_field), live.Value);
            string authored = saved.Lower <= saved.Upper ? Describe(saved.Read(_field), saved.Clamp(0))
                : "Incompatible saved limits";
            _declarations.Text = Summarize(current, authored, current == authored);
        }

        private void ShowCultureState()
        {
            var culture = _observed.Culture;
            string live = DescribeCulture(culture.Live, culture.Format.Culture);
            string saved = DescribeCulture(culture.Saved, culture.Saved ?? CultureInfo.CurrentCulture);
            _declarations.Text = Summarize(live, saved, ReferenceEquals(culture.Live, culture.Saved));
        }

        private static string DescribeCulture(CultureInfo? declared, CultureInfo effective)
        {
            string name = effective.Name.Length == 0 ? "Invariant culture" : effective.Name;
            if (declared is not null && !FieldCulture.IsNamed(declared))
            {
                name += " (custom, " + ReadNumericFormat(effective).Display(1.5m) + ")";
            }
            return (declared is null ? "Default: " : "Declared: ") + name;
        }

        private static string Summarize(string live, string saved, bool equal) =>
            equal ? live : "Live: " + live + "\nSaved: " + saved;

        private string FormatDeclaration(decimal? declared) => declared is decimal number
            ? _observed.Format.Display(number) : string.Empty;

        private string Describe(decimal? declared, decimal effective)
        {
            if (declared is decimal number) { return "Declared: " + _observed.Format.Display(number); }
            return _field switch
            {
                NumericField.Value => "Unset (" + _observed.Format.Display(effective) + ")",
                NumericField.Step => "Default: 1",
                _ => "Unbounded",
            };
        }

        private void Step(NumericBox input, int steps)
        {
            if (!CanEdit() || !TryExactNumericDraft(input.Text, _observed.Format, out decimal value)) { return; }
            decimal next;
            try { next = value + steps * _owner.Step; }
            catch (OverflowException) { next = steps < 0 ? decimal.MinValue : decimal.MaxValue; }
            input.Text = _observed.Format.Display(next);
        }

        private ValueTask Apply()
        {
            if (!CanEdit()) { return default; }
            if (_registered is { } registered) { return ApplyRegistered(registered); }
            Refresh();
            if (_oldFormatDraft == _stock!.Document.Revision)
            {
                ShowError("The number format changed. Re-enter the draft or press Escape to reload.");
                return default;
            }
            if (_staleDraft == _stock.Document.Revision)
            {
                _staleDraft = null;
                ShowError("The live or saved numeric state changed. Review the draft and press Enter again.");
                return default;
            }
            if (_field == NumericField.Culture)
            {
                // The displayed name can stand for a custom formatter or an absent declaration.
                if (!HasStockDraft(_stock)) { return default; }
                if (TryNumericCultureDraft(_stock.Text, out var culture)) { Commit(culture); }
                else { ShowError("Enter a valid culture name without control characters. Choose Default to clear the declaration."); }
                return default;
            }
            if (!TryExactNumericDraft(_stock.Text, _observed.Format, out decimal value))
            {
                ShowError("Enter an exact decimal in the displayed format. Choose Default to clear the declaration.");
                return default;
            }
            Commit(value);
            return default;
        }

        private async ValueTask ApplyRegistered(PropertyEditor editor)
        {
            int request = ++_request;
            Refresh();
            int revision = _observedRevision;
            var expected = _observed;
            using var watch = new DraftWatch(editor.Control, editor.DraftRevision);
            _session._pendingDrafts.Add(watch);
            Result<object?, Exception> result;
            bool pending;
            try
            {
                var commit = editor.CommitAsync();
                pending = !commit.IsCompleted;
                result = await commit;
            }
            finally { _session.EndPendingInspectorDraft(watch); }
            if (request != _request || !CanEdit()) { return; }
            if ((pending && (!watch.IsCurrent || revision != _observedRevision)) ||
                !MatchesEditorState(_session.ReadNumericRange(_owner), expected))
            {
                ShowError("The numeric state or draft changed during confirmation.");
                return;
            }
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_field == NumericField.Culture ? result.Value is CultureInfo : result.Value is decimal) { Commit(result.Value); }
            else { ShowError("The registered editor returned an incompatible value."); }
        }

        private bool Commit(object? value)
        {
            bool accepted = _field is NumericField.Step or NumericField.Culture
                ? _session.EditNumericExtra(_owner, _field, value, _attachment, IsCurrent, ShowError)
                : _session.EditNumericRange(_owner, _field, (decimal?)value, _attachment, IsCurrent, ShowError);
            if (!accepted || !IsCurrent())
            {
                return false;
            }
            AcceptCurrent(value);
            _registered?.Accept((IDesignValue)NumericMemberFor(_field), _owner);
            return true;
        }

        private void ShowError(string message)
        {
            if (_stock is not null) { _stock.ErrorText = message; }
            if (_registered is not null) { _registered.ErrorText = message; }
        }
    }

    private static bool TryNumericCultureDraft(string text, out CultureInfo? culture)
    {
        culture = null;
        if (text.Any(char.IsControl)) { return false; }
        try
        {
            culture = CultureInfo.GetCultureInfo(text.Trim());
            return true;
        }
        catch (CultureNotFoundException) { return false; }
    }

    private static bool TryExactNumericDraft(string text, NumericFormat format, out decimal value)
    {
        value = default;
        if (text.Any(char.IsControl)) { return false; }
        var digits = text.AsSpan().Trim();
        bool negative = TryRemoveNumericSign(ref digits, format.NegativeSign);
        if (!negative) { _ = TryRemoveNumericSign(ref digits, format.PositiveSign); }

        int point = digits.IndexOf(format.DecimalPoint.AsSpan(), StringComparison.Ordinal);
        var whole = point < 0 ? digits : digits[..point];
        var fractional = point < 0 ? ReadOnlySpan<char>.Empty : digits[(point + format.DecimalPoint.Length)..];
        if (digits.IsEmpty || point >= 0 && fractional.IsEmpty || fractional.Length > 28) { return false; }

        UInt128 coefficient = 0;
        if (!AccumulateDecimalDigits(whole, ref coefficient) || !AccumulateDecimalDigits(fractional, ref coefficient))
        {
            return false;
        }
        value = new(unchecked((int)(uint)coefficient), unchecked((int)(uint)(coefficient >> 32)),
            unchecked((int)(coefficient >> 64)), negative && coefficient != 0, (byte)fractional.Length);
        return true;
    }

    private static bool TryRemoveNumericSign(ref ReadOnlySpan<char> digits, string sign)
    {
        if (sign.Length == 0 || !digits.StartsWith(sign.AsSpan(), StringComparison.Ordinal)) { return false; }
        digits = digits[sign.Length..];
        return true;
    }

    private static bool AccumulateDecimalDigits(ReadOnlySpan<char> digits, ref UInt128 coefficient)
    {
        UInt128 limit = ((UInt128)1 << 96) - 1;
        foreach (char digit in digits)
        {
            if (digit is < '0' or > '9') { return false; }
            coefficient = (coefficient * 10) + (uint)(digit - '0');
            if (coefficient > limit) { return false; }
        }
        return true;
    }
}
