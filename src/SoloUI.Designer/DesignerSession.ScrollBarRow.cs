using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;
using ScrollField = SoloUI.Controls.ScrollBar.DesignField;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class ScrollBarRow : StackPanel
    {
        private const string _changedMessage = "The live or saved scrollbar state changed. Review the draft and press Enter again.";
        private readonly DesignerSession _session;
        private readonly ScrollBar _bar;
        private readonly ScrollField _field;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly PropertyEditor? _registered;
        private readonly NumericBox? _stock;
        private readonly InspectorValueMode _mode;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private ScrollBarBasis _basis;
        private string _clean = string.Empty;
        private bool _committing;
        private int _request;

        internal ScrollBarRow(DesignerSession session, ScrollBar bar, ScrollField field, IDesignValue entry,
            StackPanel section, PropertyEditor? registered)
        {
            _session = session;
            _bar = bar;
            _field = field;
            _entry = entry;
            _section = section;
            _attachment = bar.Attachment;
            _registered = registered;
            var editor = registered?.Control ?? (_stock = new NumericBox(Step));
            string name = field.ToString();
            _state.Name = "ScrollBarState" + name;
            editor.Name = "Property" + name;
            _mode = new(name, field == ScrollField.Value ? "No startup request" : "Default") { Change = ChangeMode };
            session.BindInspectorCompletion(editor, Apply, IsCurrent, Cancel, dirty: () => _stock is { } stock && stock.Text != _clean);
            Controls.Add(new Label { Text = field == ScrollField.Value ? "Value request" : name });
            Controls.Add(_state);
            Controls.Add(editor);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
            if (registered is not null) { session.TrackPropertyDraft(registered, Apply); }
        }

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_bar, this, _section);

        internal void RefreshOwner(ScrollBar owner)
        {
            if (!ReferenceEquals(owner, _bar) || _committing || !IsCurrent() || _bar.Attachment != _attachment) { return; }
            var current = _session.ReadScrollBarBasis(_bar, _field);
            if (_stock is not null && _stock.Text == _clean) { AcceptCurrent(keepEquivalent: true); }
            else { ShowState(current); }
        }

        private bool CanEdit()
        {
            if (_committing || !_session.CanEdit(_bar, this, _section, ShowError, ScrollBarMember(_field))) { return false; }
            if (_bar.Attachment == _attachment && !_bar.IsInternalChild) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            AcceptCurrent();
            _registered?.Accept(_entry, _bar);
            ShowError(string.Empty);
        }

        private ValueTask Apply()
        {
            if (!CanEdit() || !Admit()) { return default; }
            if (_registered is { } registered) { return ApplyRegistered(registered); }
            if (TryReadDraft(_stock!.Text, out float value, out string error)) { Commit(value); }
            else { ShowError(error); }
            return default;
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return Apply(); }
            if (!CanEdit()) { return default; }
            _request++;
            Commit(null);
            return default;
        }

        private bool Admit()
        {
            var current = _session.ReadScrollBarBasis(_bar, _field);
            if (current == _basis) { return true; }
            _basis = current;
            ShowState(current);
            ShowError(_changedMessage);
            return false;
        }

        private async ValueTask ApplyRegistered(PropertyEditor editor)
        {
            int request = ++_request;
            var basis = _basis;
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
            bool sameDraft = !pending || watch.IsCurrent;
            if (request != _request || !CanEdit()) { return; }
            if (!Admit() || basis != _basis) { return; }
            if (!sameDraft) { ShowError("The draft changed while the edit was pending."); return; }
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (result.Value is float value) { Commit(value); }
            else { ShowError("The registered editor must return a single-precision number."); }
        }

        private bool Commit(float? request)
        {
            _committing = true;
            bool accepted;
            try { accepted = _session.EditStandaloneScrollBar(_bar, _field, request, _attachment, IsCurrent, ShowError); }
            finally { _committing = false; }
            if (!IsCurrent() || _bar.Attachment != _attachment) { return false; }
            if (accepted)
            {
                AcceptCurrent(keepEquivalent: request.HasValue);
                _registered?.Accept(_entry, _bar);
            }
            else
            {
                _basis = _session.ReadScrollBarBasis(_bar, _field);
                ShowState(_basis);
            }
            return accepted;
        }

        private void AcceptCurrent(bool keepEquivalent = false)
        {
            _basis = _session.ReadScrollBarBasis(_bar, _field);
            if (_stock is not null)
            {
                float? value = _field == ScrollField.Value ? _basis.Range.Request : (float)_entry.Read(_bar)!;
                _clean = InspectorDraftText.Accept(_stock, value is float number ? Format(number) : string.Empty,
                    keepEquivalent && value.HasValue && TryReadDraft(_stock.Text, out float draft, out _) && draft == value);
            }
            ShowState(_basis);
        }

        private void ShowState(ScrollBarBasis current)
        {
            _mode.Observe(_entry.TryReadDeclared(_bar, out _));
            float? saved = current.Saved.Read(_field);
            if (_field == ScrollField.Value)
            {
                string startup = Format(_session.PredictScrollBarStartup(_bar));
                string request = Describe(current.Range.Request, "None");
                _state.Text = $"Live: {Format(current.Range.Effective)} · Request: {request}\n" +
                    $"Startup: {startup} · Saved request: {Describe(saved, "None")}";
                return;
            }
            string live = Format((float)_entry.Read(_bar)!);
            _state.Text = $"Live: {live} · Saved: {Describe(saved, $"Default ({Format(ScrollBar.DefaultDesignValue(_field))})")}";
        }

        private static string Describe(float? value, string unset) => value is float number ? Format(number) : unset;

        private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private void Step(NumericBox field, int steps)
        {
            float value = _basis.Range.Effective;
            if (field.Text.Length != 0 && !TryReadDraft(field.Text, out value, out string error))
            {
                ShowError(error);
                return;
            }
            field.Text = Format(Math.Clamp(value + steps, -float.MaxValue, float.MaxValue));
            ShowError(string.Empty);
        }

        private void ShowError(string error)
        {
            if (_stock is not null) { _stock.ErrorText = error; }
            if (_registered is not null) { _registered.ErrorText = error; }
        }

        private static bool TryReadDraft(string text, out float value, out string error)
        {
            value = 0;
            if (text.Contains('\0', StringComparison.Ordinal) ||
                !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !float.IsFinite(value))
            {
                error = "Enter a finite number or choose the default value.";
                return false;
            }
            if (value == 0 && HasNonzeroSignificand(text))
            {
                error = "The number is too small to represent as a nonzero value.";
                return false;
            }
            error = string.Empty;
            return true;
        }
    }
}
