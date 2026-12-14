using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _menuCheckedMember =
        MenuItem.DesignInfo.Members.Single(static member => member.Name == nameof(MenuItem.Checked));
    private static readonly DesignMember _menuShortcutMember =
        MenuItem.DesignInfo.Members.Single(static member => member.Name == nameof(MenuItem.Shortcut));
    private static readonly DesignMember _menuTextMember =
        MenuItem.DesignInfo.Members.Single(static member => member.Name == nameof(MenuItem.Text));
    private MenuCheckRow? _menuCheckRow;

    private static bool IsMenuValueMember(DesignMember? member) =>
        ReferenceEquals(member, _menuCheckedMember) || ReferenceEquals(member, _menuShortcutMember) ||
        ReferenceEquals(member, _menuTextMember);

    private MenuValueDraft? ReadMenuValueDraft(object owner, DesignMember member) =>
        IsMenuValueMember(member) && owner is MenuItem item ? new(item, member, ReadMenuValueEdges(item, member)) : null;

    private List<MenuValueEdge>? ReadMenuValueEdges(MenuItem item, DesignMember member)
    {
        var edges = new List<MenuValueEdge>();
        return IsLiveMenuChildOwner(item, edges, menuStructure: ReferenceEquals(member, _menuTextMember)) ? edges : null;
    }

    private static int ReadMenuEdgeRevision(Control child, Control parent) =>
        child is Menu && parent is MenuItem title ? title.SubmenuRevision : child.ParentRevision;

    private bool IsCurrentMenuValue(MenuValueDraft draft)
    {
        if (draft.Edges is not { } expected || ReadMenuValueEdges(draft.Item, draft.Member) is not { } current ||
            expected.Count != current.Count) { return false; }
        for (int index = 0; index < expected.Count; index++)
        {
            var edge = current[index];
            var captured = expected[index];
            if (!ReferenceEquals(edge.Child, captured.Child) || !ReferenceEquals(edge.Member, captured.Member) ||
                !ReferenceEquals(edge.Owner, captured.Owner) || edge.Revision != captured.Revision) { return false; }
        }
        return true;
    }

    private bool CheckMenuValue(MenuValueDraft draft, Action<string> showError)
    {
        if (IsCurrentMenuValue(draft)) { return true; }
        showError(_retiredObjectMessage);
        return false;
    }

    private static bool AdmitMenuDraft(MenuValueDraft draft, Action<string> showError)
    {
        if (draft.ObservedRevision == draft.Revision && draft.ObservedAttachment == draft.Item.Attachment) { return true; }
        draft.Observe();
        showError("The live menu item changed. Apply again to continue.");
        return false;
    }

    private PropertyEditor? CreatePropertyEditor(DesignMember member, IDesignValue value, object? initial, bool multiline)
    {
        if (!ReferenceEquals(member, _menuShortcutMember) || !_catalog.UsesStockShortcutEditor)
        {
            return _catalog.CreateEditor(value.ValueType, initial, multiline);
        }
        var binding = PrimitiveEditors.MenuShortcut();
        binding.Editor.Value = (Shortcut?)initial;
        ((TextBox)binding.Control).Placeholder = "Primary, Shift + F9";
        return new CellPropertyEditor<Shortcut?>(binding, liveText: false, draftRevision: null);
    }

    private void AddMenuShortcutPreview(DesignMember member, Control control, StackPanel section)
    {
        if (!ReferenceEquals(member, _menuShortcutMember) || !_catalog.UsesStockShortcutEditor || control is not TextBox input)
        {
            return;
        }
        var preview = new Label { Name = "MenuShortcutPreview" };
        void Refresh()
        {
            preview.Text = PrimitiveEditors.TryMenuShortcut(input.Text, out var shortcut)
                ? shortcut is { } chord ? chord.ToString() : "No shortcut"
                : string.Empty;
        }
        Refresh();
        section.Controls.Add(preview);
        input.TextChanged += (_, _) => { Refresh(); return default; };
    }

    private bool EditMenuValue(MenuValueDraft draft, IDesignValue entry, Control row, StackPanel section,
        Action<string> showError, object? proposed, bool reset)
    {
        if (!CheckMenuValue(draft, showError)) { return false; }
        return EditValue(draft.Item, draft.Member, entry, row, section, showError,
            () => ChangeMenuValue(draft, entry, proposed, reset));
    }

    private void ChangeMenuValue(MenuValueDraft draft, IDesignValue entry, object? proposed, bool reset)
    {
        int attachment = draft.Item.Attachment;
        int revision = draft.Revision;
        var previous = entry.Read(draft.Item);
        if (reset) { entry.Reset(draft.Item); }
        else { entry.SetValue(draft.Item, proposed); }
        if (draft.Item.Attachment != attachment || !IsCurrentMenuValue(draft))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }

        // Only the submitted setter may change this member before saved output and history are published.
        object? expected = reset ? ReadDefaultMenuValue(draft.Member) : proposed;
        if (draft.Revision != revision + (Equals(expected, previous) ? 0 : 1))
        {
            throw new StaleHistoryException("The application changed the menu item during the edit.");
        }
    }

    private static object? ReadDefaultMenuValue(DesignMember member)
    {
        if (ReferenceEquals(member, _menuCheckedMember)) { return false; }
        return ReferenceEquals(member, _menuTextMember) ? string.Empty : null;
    }

    private static int ReadMenuValueRevision(MenuItem item, DesignMember member)
    {
        if (ReferenceEquals(member, _menuCheckedMember)) { return item.CheckedRevision; }
        return ReferenceEquals(member, _menuTextMember) ? item.TextRevision : item.ShortcutRevision;
    }

    private bool TryAddMenuCheckRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || !ReferenceEquals(member, _menuCheckedMember) ||
            ReadMenuValueDraft(owner, member) is not { } draft)
        {
            return false;
        }
        _menuCheckRow = new(this, draft, entry, section);
        return true;
    }

    private void OnInspectorMenuItemCheckChanged(MenuItem item)
    {
        if (_menuCheckRow is { } row && ReferenceEquals(row.Item, item)) { row.RefreshLive(); }
    }

    private sealed class MenuValueDraft(MenuItem item, DesignMember member, List<MenuValueEdge>? edges)
    {
        internal MenuItem Item { get; } = item;
        internal DesignMember Member { get; } = member;
        internal List<MenuValueEdge>? Edges { get; } = edges;
        internal int Revision => ReadMenuValueRevision(Item, Member);
        internal int ObservedRevision { get; private set; } = ReadMenuValueRevision(item, member);
        internal int ObservedAttachment { get; private set; } = item.Attachment;

        internal void Observe()
        {
            ObservedRevision = Revision;
            ObservedAttachment = Item.Attachment;
        }
    }

    private readonly record struct MenuValueEdge(Control Child, DesignMember Member, Control Owner, int Revision);

    private sealed class MenuCheckRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly MenuValueDraft _draft;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyChecked", HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Name = "MenuCheckedError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly MenuItem _unchecked;
        private readonly MenuItem _checked;
        private readonly MenuItem _defaultChoice;
        private OpenCheck? _open;

        internal MenuCheckRow(DesignerSession session, MenuValueDraft draft, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _entry = entry;
            _section = section;
            _unchecked = AddChoice("Unchecked", false);
            _checked = AddChoice("Checked", true);
            _choice.OpenChoices = Open;
            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            Controls.Add(new Label { Text = "Checked" });
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            Refresh();
        }

        internal MenuItem Item => _draft.Item;

        internal void RefreshLive()
        {
            if (_session.IsCurrentMenuValue(_draft)) { Refresh(); }
        }

        private void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(Item, this, _section)) { return; }
            bool declared = _entry.TryReadDeclared(Item, out _);
            _choice.Text = Item.Checked ? "Checked" : declared ? "Unchecked" : "Unchecked (default)";
            _checked.Checked = declared && Item.Checked;
            _unchecked.Checked = declared && !Item.Checked;
            _defaultChoice.Checked = !declared;
        }

        private MenuItem AddChoice(string label, bool value)
        {
            var item = new MenuItem(label) { Name = "MenuCheckChoice" + label };
            item.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !_session.IsInspectorControlCurrent(Item, this, _section) ||
                !_session.CheckMenuValue(_draft, ShowError)) { return default; }
            Refresh();
            int revision = _draft.Revision;
            int attachment = Item.Attachment;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _open = new(popup, revision, attachment);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_open?.Popup, popup)) { _open = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(bool? value)
        {
            var open = _open;
            _open = null;
            if (open is not { Popup.IsOpen: true } pending ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, pending.Popup)) { return default; }
            if (pending.Attachment != Item.Attachment || pending.Revision != _draft.Revision)
            {
                ShowError("The live menu item changed. Open the choices again.");
                return default;
            }
            _ = _session.EditMenuValue(_draft, _entry, this, _section, ShowError, value.GetValueOrDefault(), reset: !value.HasValue);
            Refresh();
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct OpenCheck(Popup Popup, int Revision, int Attachment);
    }
}
