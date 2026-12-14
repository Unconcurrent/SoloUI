using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private LinkCaptionRow? _linkCaptionRow;

    private void OnLinkCaptionChanged(LinkLabel link) => _linkCaptionRow?.Refresh(link);

    private sealed class LinkCaptionRow
    {
        private readonly DesignerSession _session;
        private readonly LinkLabel _link;
        private readonly RevisionedProperty _property;
        private readonly TextField _input;
        private readonly StackPanel _section;
        private readonly InspectorValueMode _mode;
        private RevisionedBasis _basis;
        private bool _publishing;
        private bool _synchronizing;
        private bool _reviewDraft;

        internal LinkCaptionRow(DesignerSession session, LinkLabel link, RevisionedProperty property,
            TextField input, StackPanel section, InspectorValueMode mode)
        {
            _session = session;
            _link = link;
            _property = property;
            _input = input;
            _section = section;
            _mode = mode;
            _basis = property.Read(session);
            session.TrackInspectorDraft(input, () => !_synchronizing && !_reviewDraft && input.Text != _link.Text, () =>
            {
                Commit(reset: false);
                return default;
            });
            input.KeyDown += (_, args) =>
            {
                if (_reviewDraft && !args.Handled && !args.IsRepeat && args.Key is Key.Enter or Key.NumpadEnter)
                {
                    args.Handled = true;
                    Commit(reset: false);
                    return default;
                }
                return session.HandleLiveTextHistory(args);
            };
            mode.Change = useDefault =>
            {
                session._textEdit = null;
                Commit(reset: useDefault);
                return default;
            };
        }

        internal void Refresh(LinkLabel link)
        {
            if (link != _link || _publishing || !Current() || _link.Attachment != _property.Attachment) { return; }

            if (ReferenceEquals(_session._textEdit?.Editor, _input)) { _session._textEdit = null; }
            if (_input.IsFocused || _reviewDraft) { return; }
            _basis = _property.Read(_session);
            _mode.Observe(_basis.State.HasLiveDeclaration);
            SynchronizeInput();
        }

        private bool Current() => _session.IsInspectorControlCurrent(_link, _input, _section);

        private void Error(string message) => _input.ErrorText = message;

        private bool Admit()
        {
            if (!_session.CanEdit(_link, _input, _section, Error, LinkLabel.CaptionMember)) { return false; }
            if (_link.Attachment != _property.Attachment)
            {
                Error(_retiredObjectMessage);
                return false;
            }

            var current = _property.Read(_session);
            if (current == _basis) { return true; }

            _basis = current;
            _mode.Observe(_basis.State.HasLiveDeclaration);
            _session._textEdit = null;
            _reviewDraft = true;
            Error("The live caption changed. Review the draft and press Enter to apply it.");
            return false;
        }

        private void Commit(bool reset)
        {
            if (!Admit()) { return; }

            var before = _basis.State;
            string? value = reset ? null : _input.Text;
            var desired = before with
            {
                HasLiveDeclaration = !reset,
                LiveValue = value,
                Declaration = reset ? null : new(_link, LinkLabel.CaptionMember, value),
            };
            _publishing = true;
            try
            {
                _property.Publish(_session, before, desired, _basis.Revision, Current);
                _basis = _property.Read(_session);
                _mode.Observe(_basis.State.HasLiveDeclaration);
                _session.RecordRevisionedEdit(_property, before, _basis.State, reset ? null : _input);
                _reviewDraft = false;
                if (reset) { SynchronizeInput(); }
                Error(string.Empty);
                _session._surface?.InvalidateOverlay();
            }
            catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
            {
                if (Current()) { Error(failure.Message); }
            }
            finally { _publishing = false; }
        }

        private void SynchronizeInput()
        {
            _synchronizing = true;
            try { _input.Text = _link.Text; }
            finally { _synchronizing = false; }
        }
    }
}
