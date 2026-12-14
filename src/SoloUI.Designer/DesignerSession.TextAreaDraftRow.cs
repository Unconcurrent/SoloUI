using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class TextAreaDraftRow<T> : StackPanel where T : struct
    {
        private readonly DesignerSession _session;
        private readonly TextArea _area;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly PropertyEditor? _editor;
        private readonly NumericBox? _stock;
        private readonly InspectorValueMode _mode;
        private readonly T _defaultValue;
        private readonly Func<string, T?>? _parse;
        private readonly int _attachment;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private TextAreaValueBasis<T> _observed;
        private DraftWatch? _supersededDraft;
        private long _acceptedRevision;
        private int _request;

        internal TextAreaDraftRow(DesignerSession session, TextArea area, DesignMember member, IDesignValue entry,
            StackPanel section, PropertyEditor? editor, T defaultValue, Func<string, T?>? parse)
        {
            _session = session;
            _area = area;
            _member = member;
            _entry = entry;
            _section = section;
            _editor = editor;
            _defaultValue = defaultValue;
            _parse = parse;
            _attachment = area.Attachment;

            var input = editor?.Control ?? (_stock = new NumericBox(StepLines) { VisibleCharacters = 12 });
            input.Name = "Property" + member.Name;
            _state.Name = "TextAreaState" + member.Name;
            _mode = new(member.Name, "Default") { Change = ChangeMode };
            session.BindInspectorCompletion(input, Apply, IsCurrent, Cancel,
                dirty: () => _stock is { } stock && stock.Document.Revision != _acceptedRevision);
            Controls.Add(new Label { Text = member == _textAreaVisibleLines ? "Visible lines" : member.Name });
            Controls.Add(_state);
            Controls.Add(input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
            if (editor is not null) { session.TrackPropertyDraft(editor, Apply); }
        }

        protected override void OnDetached(Window window)
        {
            ClearSupersededDraft();
            base.OnDetached(window);
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            AcceptCurrent();
            _editor?.ResetDraft(_entry.Read(_area));
            ShowError(string.Empty);
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return Apply(); }
            _request++;
            if (CanEdit()) { Commit(null); }
            return default;
        }

        private void StepLines(NumericBox input, int steps)
        {
            if (_parse!(input.Text) is not int value)
            {
                ShowError("Enter a positive whole number in the Int32 range.");
                return;
            }
            input.Text = Math.Clamp((long)value + steps, 1, int.MaxValue).ToString(CultureInfo.InvariantCulture);
            ShowError(string.Empty);
        }

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_area, this, _section);

        private bool CanEdit()
        {
            if (!IsCurrent()) { return false; }
            if (_session.CanPublishTextAreaValue(_area, _attachment)) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        internal void RefreshOwner(Control owner)
        {
            if (ReferenceEquals(owner, _area) && IsCurrent()) { Refresh(); }
        }

        private TextAreaValueBasis<T> ReadBasis() => _session.ReadTextAreaValueBasis<T>(_area, _member);

        private void Refresh()
        {
            var current = ReadBasis();
            if (current == _observed) { return; }
            if (_stock is { } stock && stock.Document.Revision == _acceptedRevision)
            {
                AcceptCurrent();
                return;
            }
            ClearSupersededDraft();
            if (_editor is { } editor) { _supersededDraft = new(editor.Control, editor.DraftRevision); }
            else if (_stock is { } input) { _supersededDraft = new(input, () => input.Document.Revision); }
            Show(current);
        }

        private void AcceptCurrent(T? submitted = null)
        {
            ClearSupersededDraft();
            Show(ReadBasis());
            if (_stock is { } stock)
            {
                T accepted = _observed.State.Live ?? _defaultValue;
                InspectorDraftText.Accept(stock, Format(accepted),
                    submitted is T value && EqualityComparer<T>.Default.Equals(value, accepted));
                _acceptedRevision = stock.Document.Revision;
            }
        }

        private void ClearSupersededDraft()
        {
            _supersededDraft?.Dispose();
            _supersededDraft = null;
        }

        private void Show(TextAreaValueBasis<T> basis)
        {
            _observed = basis;
            _mode.Observe(basis.State.Live.HasValue);
            _state.Text = $"Live: {Describe(basis.State.Live)} · Saved: {Describe(basis.State.Saved)}";
        }

        private string Describe(T? value) => value is T declared ? "Explicit: " + Format(declared) : "Default: " + Format(_defaultValue);

        private static string Format(T value) => value is bool flag ? flag ? "On" : "Off"
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        private async ValueTask Apply()
        {
            if (!CanEdit()) { return; }
            int request = ++_request;
            Refresh();
            bool superseded = _supersededDraft?.IsCurrent == true;
            ClearSupersededDraft();
            if (superseded)
            {
                ShowError("The live or saved text area setting changed. Review the draft and press Enter again.");
                return;
            }

            if (_stock is { } stock)
            {
                if (_parse!(stock.Text) is T value) { Commit(value); }
                else { ShowError("Enter a positive whole number in the Int32 range."); }
                return;
            }
            await ApplyRegistered(_editor!, request);
        }

        private async ValueTask ApplyRegistered(PropertyEditor editor, int request)
        {
            var expected = _observed;
            using var watch = new DraftWatch(editor.Control, editor.DraftRevision);
            _session._pendingDrafts.Add(watch);
            Result<object?, Exception> result;
            bool pending;
            try
            {
                var task = editor.CommitAsync();
                pending = !task.IsCompleted;
                result = await task;
            }
            finally { _session.EndPendingInspectorDraft(watch); }
            if (request != _request || !CanEdit()) { return; }
            if ((pending && !watch.IsCurrent) || ReadBasis() != expected)
            {
                ShowError("The text area setting or draft changed while the edit was pending.");
                return;
            }
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (result.Value is T value) { Commit(value); }
            else { ShowError("The registered editor returned an incompatible value."); }
        }

        private void Commit(T? value)
        {
            if (!_session.EditTextAreaValue(_area, _member, _attachment, value, IsCurrent, ShowError)) { return; }
            AcceptCurrent(value);
            _editor?.Accept(_entry, _area);
        }

        private void ShowError(string error)
        {
            if (_stock is not null) { _stock.ErrorText = error; }
            if (_editor is not null) { _editor.ErrorText = error; }
        }
    }
}
