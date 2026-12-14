using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static string DescribePage(TabPage? page, int index) =>
        page is null ? "None" : $"{index} · {(page.Text.Length == 0 ? page.Name : page.Text)}";

    private string DescribeTabSelection(TabView view)
    {
        var saved = SavedTabPage(view);
        var declared = view.DesignDeclaredPage;
        string startup = saved is null ? "Default" : DescribePage(saved, SavedTabOrdinal(view, saved));
        string liveDeclaration = DescribePage(declared, declared is null ? -1 : view.Pages.IndexOf(declared));
        return $"Live: {DescribePage(view.SelectedPage, view.SelectedIndex)} · Declared: {liveDeclaration}\nSaved: {startup}";
    }

    private sealed class TabSelectionRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly TabView _view;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertySelectedIndex", HorizontalAlignment = Alignment.Start };
        private readonly Label _state = new() { Name = "TabSelectionState", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "TabSelectionError", Wrapping = TextWrapping.Wrap, Visible = false };
        private (Popup Popup, TabSelectionBasis Basis)? _opened;

        internal TabSelectionRow(DesignerSession session, TabView view, StackPanel section)
        {
            _session = session;
            _view = view;
            _section = section;
            _attachment = view.Attachment;
            _choice.OpenChoices = Open;
            Controls.Add(new Label { Text = "Selected tab" });
            Controls.Add(_state);
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            Refresh();
        }

        internal void Refresh()
        {
            if (!IsCurrent() || _view.Attachment != _attachment) { return; }
            _state.Text = _session.DescribeTabSelection(_view);
            _choice.Text = _view.Pages.Count == 0 ? "No pages" : "Choose page";
            _choice.Enabled = _view.DesignDeclaredPage is not null || _session.AuthoredPages(_view).Any(page => page.Parent == _view);
            foreach (var command in _choice.Choices.Controls.OfType<TabCommand>())
            {
                command.Checked = ReferenceEquals(command.Target.Page, _view.SelectedPage);
            }
        }

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_view, this, _section);

        private bool CanEdit()
        {
            if (!_session.CanEdit(_view, this, _section, ShowError, _tabSelectedIndexMember)) { return false; }
            if (_view.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            var items = _choice.Choices.Controls;
            while (items.Count > 0)
            {
                var item = items[^1];
                items.RemoveAt(items.Count - 1);
                item.Dispose();
            }
            var authored = _session.AuthoredPages(_view).ToHashSet();
            AddDefaultChoice(_choice, "Default page", () => Choose(null)).Checked = _view.DesignDeclaredPage is null;
            for (int index = 0; index < _view.Pages.Count; index++)
            {
                var page = _view.Pages[index];
                if (!authored.Contains(page)) { continue; }
                string label = DescribePage(page, index);
                if (page.Name.Length != 0 && page.Name != page.Text && page.Text.Length != 0) { label += $" ({page.Name})"; }
                var item = new TabCommand(label, new(page)) { Checked = page == _view.SelectedPage };
                item.Click += (_, _) => Choose(item.Target);
                items.Add(item);
            }
            var basis = _session.ReadTabSelectionBasis(_view);
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = (popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(TabPageStamp? target)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            if (target is { } stamped && !stamped.IsCurrent(_view) || _session.ReadTabSelectionBasis(_view) != expected.Basis)
            {
                ShowError("The tab selection or membership changed. Open the choices again.");
                return default;
            }
            Commit(target?.Page, reset: target is null);
            return default;
        }

        private void Commit(TabPage? page, bool reset) => _session.EditTabSelection(_view, page, reset, _attachment, IsCurrent, ShowError);

        private void ShowError(string error)
        {
            _error.Text = error;
            _error.Visible = error.Length != 0;
        }

        private sealed class TabCommand(string text, TabPageStamp target) : MenuItem(text)
        {
            internal TabPageStamp Target { get; } = target;
        }
    }

    private sealed class RegisteredTabRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _owner;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly PropertyEditor _editor;
        private readonly InspectorValueMode _mode;
        private readonly int _attachment;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private RegisteredTabBasis _basis;
        private int _request;
        private bool _committing;

        internal RegisteredTabRow(DesignerSession session, Control owner, DesignMember member, IDesignValue entry,
            StackPanel section, PropertyEditor editor)
        {
            _session = session;
            _owner = owner;
            _member = member;
            _entry = entry;
            _section = section;
            _editor = editor;
            _attachment = owner.Attachment;
            _basis = Read();
            editor.Control.Name = "Property" + member.Name;
            _mode = new(member.Name, "Default");
            _mode.Change = useDefault =>
            {
                if (!useDefault) { return Apply(); }
                _request++;
                if (CanEdit()) { Commit(null, reset: true); }
                return default;
            };
            session.BindInspectorCompletion(editor.Control, Apply, IsCurrent, () =>
            {
                _request++;
                _basis = Read();
                _editor.Accept(_entry, _owner);
                Refresh();
            });
            Controls.Add(new Label { Text = member.Name });
            Controls.Add(_state);
            Controls.Add(editor.Control);
            Controls.Add(_mode);
            section.Controls.Add(this);
            session.TrackPropertyDraft(editor, Apply);
            Refresh();
        }

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_owner, this, _section);

        internal void Refresh()
        {
            if (!IsCurrent() || _owner.Attachment != _attachment || _committing) { return; }
            _mode.Observe(_entry.TryReadDeclared(_owner, out _));
            if (_owner is TabView view) { _state.Text = _session.DescribeTabSelection(view); }
            else if (_owner is TabPage page)
            {
                _state.Text = $"Live: {page.CanClose} · Saved: {_session.ReadTabCloseBasis(page).Saved is not null}";
            }
        }

        private bool CanEdit()
        {
            if (_committing || !_session.CanEdit(_owner, this, _section, ShowError, _member)) { return false; }
            if (_owner.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private RegisteredTabBasis Read() => _owner is TabView view
            ? new(_session.ReadTabSelectionBasis(view), view.DesignPageOrderRevision, null)
            : new(null, 0, _session.ReadTabCloseBasis((TabPage)_owner));

        private bool Admit()
        {
            var current = Read();
            if (current == _basis) { return true; }
            _basis = current;
            ShowError("The live or saved tab state changed. Review the draft and press Enter again.");
            return false;
        }

        private async ValueTask Apply()
        {
            if (!CanEdit() || !Admit()) { return; }
            int request = ++_request;
            var basis = _basis;
            using var watch = new DraftWatch(_editor.Control, _editor.DraftRevision);
            _session._pendingDrafts.Add(watch);
            Result<object?, Exception> result;
            bool pending;
            try
            {
                var task = _editor.CommitAsync();
                pending = !task.IsCompleted;
                result = await task;
            }
            finally { _session.EndPendingInspectorDraft(watch); }
            if (request != _request || !CanEdit()) { return; }
            bool currentDraft = !pending || watch.IsCurrent;
            if (request != _request || !CanEdit() || !Admit() || basis != _basis) { return; }
            if (!currentDraft) { ShowError("The draft changed while the edit was pending."); }
            else if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else { Commit(result.Value, reset: false); }
        }

        private bool Commit(object? value, bool reset)
        {
            _committing = true;
            bool accepted;
            try { accepted = CommitValue(value, reset); }
            finally { _committing = false; }
            if (!IsCurrent() || _owner.Attachment != _attachment) { return false; }
            _basis = Read();
            Refresh();
            if (accepted) { _editor.Accept(_entry, _owner); }
            return accepted;
        }

        private bool CommitValue(object? value, bool reset)
        {
            if (_owner is TabPage page && (reset || value is bool))
            {
                return _session.EditTabClose(page, _entry, this, _section, ShowError, reset ? null : (bool)value!, _attachment);
            }
            if (_owner is TabView view)
            {
                if (reset || value is -1 && view.Pages.Count == 0)
                {
                    return _session.EditTabSelection(view, null, reset: true, _attachment, IsCurrent, ShowError);
                }
                if (value is int index && (uint)index < (uint)view.Pages.Count)
                {
                    return _session.EditTabSelection(view, view.Pages[index], reset: false, _attachment, IsCurrent, ShowError);
                }
            }
            ShowError("Choose an existing page index, or -1 when the tab view is empty.");
            return false;
        }

        private void ShowError(string error) => _editor.ErrorText = error;

        private readonly record struct RegisteredTabBasis(TabSelectionBasis? Selection, int OrderRevision, TabCloseBasis? CanClose);
    }
}
