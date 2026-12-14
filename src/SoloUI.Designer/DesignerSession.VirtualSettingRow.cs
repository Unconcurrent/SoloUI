using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class VirtualSettingRow<T> : StackPanel where T : struct
    {
        private readonly DesignerSession _session;
        private readonly VirtualItemsView _owner;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly PropertyEditor? _registered;
        private readonly NumericBox? _stock;
        private readonly InspectorValueMode _mode;
        private readonly T _defaultValue;
        private readonly Func<string, T?> _parse;
        private readonly int _attachment;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private Basis _basis;
        private long _acceptedRevision;
        private bool _staleDraft;
        private int _request;

        internal VirtualSettingRow(DesignerSession session, VirtualItemsView owner, DesignMember member, IDesignValue entry,
            StackPanel section, PropertyEditor? registered, T defaultValue, Func<string, T?> parse, Func<T, int, T> step)
        {
            _session = session;
            _owner = owner;
            _member = member;
            _entry = entry;
            _section = section;
            _registered = registered;
            _defaultValue = defaultValue;
            _parse = parse;
            _attachment = owner.Attachment;
            var input = registered?.Control ?? (_stock = new NumericBox((field, steps) =>
            {
                if (parse(field.Text) is T value)
                {
                    field.Text = Format(step(value, steps));
                    field.ErrorText = string.Empty;
                }
                else { ShowError(InvalidNumberMessage()); }
            }));
            input.Name = "Property" + member.Name;
            _state.Name = "VirtualSetting" + member.Name;
            _mode = new(member.Name, "Default") { Change = ChangeMode };
            session.BindInspectorCompletion(input, Apply, IsCurrent, Cancel,
                dirty: () => _stock is { } stock && stock.Document.Revision != _acceptedRevision);
            Controls.Add(new Label { Text = member.Name });
            Controls.Add(_state);
            Controls.Add(input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
            if (registered is not null) { session.TrackPropertyDraft(registered, Apply); }
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return Apply(); }
            _request++;
            if (CanEdit()) { Commit(null); }
            return default;
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            AcceptCurrent();
            _registered?.ResetDraft(_entry.Read(_owner));
            ShowError(string.Empty);
        }

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_owner, this, _section);

        private bool CanEdit()
        {
            if (!_session.CanEdit(_owner, this, _section, ShowError, _member)) { return false; }
            if (_owner.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        internal void RefreshOwner(VirtualItemsView owner)
        {
            if (ReferenceEquals(owner, _owner) && IsCurrent()) { Refresh(); }
        }

        private Basis Read() => new(VirtualSettingRevision(_owner, _member), VirtualDeclaration(_owner, _entry) as T?,
            _session._document.Declaration(_owner, _member)?.Value as T?);

        private void Refresh()
        {
            var current = Read();
            if (current == _basis) { return; }
            if (_stock is { } stock)
            {
                if (stock.Document.Revision == _acceptedRevision) { AcceptCurrent(); return; }
                _staleDraft = true;
                _basis = current;
            }
            Show(current);
        }

        private void AcceptCurrent(T? submitted = null)
        {
            _basis = Read();
            _staleDraft = false;
            Show(_basis);
            if (_stock is { } stock)
            {
                T accepted = _basis.Live ?? _defaultValue;
                InspectorDraftText.Accept(stock, Format(accepted),
                    submitted is T value && EqualityComparer<T>.Default.Equals(value, accepted));
                _acceptedRevision = stock.Document.Revision;
            }
        }

        private void Show(Basis basis)
        {
            _mode.Observe(basis.Live.HasValue);
            _state.Text = $"Live: {Describe(basis.Live)} · Saved: {Describe(basis.Saved)}";
        }

        private string Describe(T? value)
        {
            var actual = value ?? _defaultValue;
            string text = _member == _virtualHeight && actual is 0f ? "Auto" : Format(actual);
            return (value.HasValue ? "Explicit: " : "Default: ") + text;
        }

        private static string Format(T value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        private ValueTask Apply()
        {
            if (!CanEdit()) { return default; }
            if (_registered is { } registered)
            {
                int request = ++_request;
                return _session.ApplyGuardedDraftAsync(registered, () => request == _request && CanEdit() && AdmitRegistered(),
                    value => value is T typed && Commit(typed), () => registered.Accept(_entry, _owner));
            }

            Refresh();
            if (_staleDraft)
            {
                _staleDraft = false;
                ReportChanged();
            }
            else if (_parse(_stock!.Text) is T value) { Commit(value); }
            else { ShowError(InvalidNumberMessage()); }
            return default;
        }

        private bool AdmitRegistered()
        {
            var current = Read();
            if (current == _basis) { return true; }
            _basis = current;
            Show(current);
            ReportChanged();
            return false;
        }

        private bool Commit(T? value)
        {
            bool committed = _session.EditVirtualSetting(_owner, _member, _entry, _attachment, value, IsCurrent, ShowError);
            if (committed) { AcceptCurrent(value); }
            return committed;
        }

        private string InvalidNumberMessage() => _member == _virtualCache
            ? "Enter a whole number from zero to Int32 maximum."
            : "Enter a finite nonnegative height. Zero selects Auto.";

        private void ReportChanged() => ShowError("The live or saved setting changed. Review the draft and press Enter again.");

        private void ShowError(string error)
        {
            if (_stock is not null) { _stock.ErrorText = error; }
            if (_registered is not null) { _registered.ErrorText = error; }
        }

        private readonly record struct Basis(long Revision, T? Live, T? Saved);
    }
}
