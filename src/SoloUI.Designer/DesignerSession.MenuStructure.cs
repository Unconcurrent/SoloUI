using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _menuControls =
        Menu.DesignInfo.Members.Single(member => member.Name == nameof(Menu.Controls));
    private static readonly DesignMember _menuBarControls =
        MenuBar.DesignInfo.Members.Single(member => member.Name == nameof(MenuBar.Controls));
    private long _menuSelectionRevision;
    private MenuSelection? _menuSelection;

    private static MenuCollection? MenuCollectionOf(object owner, DesignMember member) => owner switch
    {
        Menu menu when ReferenceEquals(member, _menuControls) => new(menu, member, menu.Controls),
        MenuBar bar when ReferenceEquals(member, _menuBarControls) => new(bar, member, bar.Controls),
        _ => null,
    };

    private bool IsReachableMenuContext(ContextMenu context)
    {
        if (!IsActive || !_document.IsIncluded(context) || context.OwnerItem is not null || context.IsDisposingOrDisposed) { return false; }
        var popup = context.ShowingPopup;
        if (popup is null && (context.Parent is not null || context.Surface is not null || context.Window is not null)) { return false; }
        foreach (var relation in _document.Content)
        {
            if (!ReferenceEquals(relation.Member, _contextMenuMember) || !ReferenceEquals(relation.Value, context) ||
                relation.Instance is not Control source || !ReferenceEquals(source.ContextMenu, context) ||
                !IsLiveAuthoringOwner(source)) { continue; }
            if (popup is null || ReferenceEquals(context.SourceControl, source) && popup.PresentsBorrowedContent(context, source))
            {
                return true;
            }
        }
        return false;
    }

    private MenuEdit CaptureMenuEdit(MenuCollection collection, bool trackSelection = true)
    {
        if (trackSelection) { VerifyMenuSelection(); }
        List<MenuValueEdge> edges = [];
        if (!IsLiveMenuChildOwner(collection.Owner, edges, menuStructure: true))
        {
            throw new InvalidOperationException("The menu is unavailable in the original showing.");
        }
        var saved = DeclaredChildren(collection.Owner, collection.Member);
        var live = collection.Items.ToArray();
        if (!SameMenuOrder(live.Where(_document.IsIncluded), saved))
        {
            throw new StaleHistoryException("The live authored menu order differs from the saved order.");
        }
        return new(collection, edges.ToArray(), saved, live, live.Select(child => child.ParentRevision).ToArray(),
            trackSelection ? _menuSelectionRevision : null);
    }

    private static bool SameMenuOrder(IEnumerable<object?> left, IEnumerable<object?> right) =>
        left.SequenceEqual(right, ReferenceEqualityComparer.Instance);

    private void VerifyMenuEdit(MenuEdit edit, IEnumerable<Control> desired, Control? removed = null)
    {
        var collection = edit.Collection;
        if (edit.Selection.HasValue && !ReferenceEquals(_selected, removed)) { VerifyMenuSelection(); }
        List<MenuValueEdge> current = [];
        if (!IsLiveMenuChildOwner(collection.Owner, current, menuStructure: true) ||
            !SameMenuEdges(current, edit.Edges) || edit.Selection is long selection && selection != _menuSelectionRevision ||
            !SameMenuOrder(DeclaredChildren(collection.Owner, collection.Member), edit.Saved))
        {
            throw new InvalidOperationException("The menu or selected item changed during this edit.");
        }
        if (!SameMenuOrder(collection.Items, desired) || !SameMenuChildRevisions(edit, removed))
        {
            throw new InvalidOperationException("The application changed the menu contents during this edit.");
        }
    }

    private MenuSelection? CaptureMenuSelection(object selected)
    {
        if (selected is not Control control || !IsMenuStructureSelection(control)) { return null; }
        List<MenuValueEdge> edges = [];
        return new(control, IsLiveMenuChildOwner(control, edges, menuStructure: true) ? edges.ToArray() : null);
    }

    private bool IsMenuStructureSelection(Control control) => control is Menu or MenuBar ||
        control is MenuItem or Separator && FindOwner(control) is { } position &&
        MenuCollectionOf(position.Owner, position.Member) is not null;

    private void VerifyMenuSelection()
    {
        if (_menuSelection is not { } selection) { return; }
        List<MenuValueEdge> current = [];
        if (!ReferenceEquals(_selected, selection.Control) || selection.Edges is not { } expected ||
            !IsLiveMenuChildOwner(selection.Control, current, menuStructure: true) || !SameMenuEdges(current, expected))
        {
            throw new InvalidOperationException("The selected menu item or owner changed. Select it again to continue.");
        }
    }

    private static bool SameMenuEdges(IReadOnlyList<MenuValueEdge> current, IReadOnlyList<MenuValueEdge> expected)
    {
        if (current.Count != expected.Count) { return false; }
        for (int index = 0; index < current.Count; index++)
        {
            var actual = current[index];
            var edge = expected[index];
            if (!ReferenceEquals(actual.Child, edge.Child) || !ReferenceEquals(actual.Owner, edge.Owner) ||
                !ReferenceEquals(actual.Member, edge.Member) || actual.Revision != edge.Revision) { return false; }
        }
        return true;
    }

    private static bool SameMenuChildRevisions(MenuEdit edit, Control? removed)
    {
        for (int index = 0; index < edit.Live.Length; index++)
        {
            var child = edit.Live[index];
            int increment = ReferenceEquals(child, removed) ? 1 : 0;
            if (child.ParentRevision != edit.Revisions[index] + increment) { return false; }
        }
        return true;
    }

    private OwnedPosition? TryInsertMenuChild(MenuCollection collection, object candidate, int? liveIndex, MenuEdit? admission,
        out Exception? failure)
    {
        failure = null;
        try
        {
            var edit = admission ?? CaptureMenuEdit(collection);
            VerifyMenuEdit(edit, edit.Live);
            var child = VerifyMenuCandidate(collection, candidate);
            int index = Math.Min(liveIndex ?? edit.Live.Length, edit.Live.Length);
            int revision = child.ParentRevision;
            collection.Items.Insert(index, child);
            VerifyMenuInsertion(edit, child, index, revision);
            int authoredIndex = edit.Live.Take(index).Count(_document.IsIncluded);
            object[] saved = [.. edit.Saved.Take(authoredIndex), child, .. edit.Saved.Skip(authoredIndex)];
            return new(collection.Owner, collection.Member, edit.Saved, saved, child, index, MenuEdges: edit.Edges);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            failure = error;
            return null;
        }
    }

    private void VerifyMenuInsertion(MenuEdit edit, Control child, int index, int revision)
    {
        var desired = edit.Live.ToList();
        desired.Insert(index, child);
        VerifyMenuEdit(edit, desired);
        if (!ReferenceEquals(child.Parent, edit.Collection.Owner) || child.ParentRevision != revision + 1 || child.IsDisposingOrDisposed)
        {
            throw new InvalidOperationException("The application moved the new menu item during insertion.");
        }
    }

    private static Control VerifyMenuCandidate(MenuCollection collection, object candidate)
    {
        if (candidate is not MenuItem && (collection.Owner is not Menu || candidate is not Separator))
        {
            throw new InvalidOperationException(collection.Owner is MenuBar
                ? "A menu bar holds only MenuItem controls." : "A menu holds only MenuItem and Separator controls.");
        }
        var child = (Control)candidate;
        if (child.IsDisposingOrDisposed || child.Parent is not null || child.Surface is not null || child.LogicalToolTipOwner is not null)
        {
            throw new InvalidOperationException("The menu item is currently unavailable for insertion.");
        }
        return child;
    }

    private void RemoveMenuChild(MenuCollection collection, OwnedPosition position, object[] removed, MenuEdit? admission = null)
    {
        var edit = admission ?? CaptureMenuEdit(collection, trackSelection: false);
        var child = (Control)position.Child;
        int index = Array.FindIndex(edit.Live, item => ReferenceEquals(item, child));
        if (index < 0 || !ReferenceEquals(child.Parent, collection.Owner))
        {
            throw new InvalidOperationException("The selected menu item has left its owner.");
        }
        collection.Items.RemoveAt(index);
        VerifyMenuEdit(edit, edit.Live.Where(item => !ReferenceEquals(item, child)), child);
        if (child.IsDisposingOrDisposed || child.Parent is not null || child.Surface is not null || child.LogicalToolTipOwner is not null)
        {
            throw new InvalidOperationException("The application took the menu item during removal.");
        }
        _document.RecordContent(collection.Owner, collection.Member, position.Without);
        _document.Include(removed, include: false);
        RefreshTree();
        Select(collection.Owner);
    }

    private ValueTask DeleteMenuSelection(MenuCollection menu, OwnedPosition position)
    {
        try
        {
            var edit = CaptureMenuEdit(menu);
            var captured = position with { MenuEdges = edit.Edges };
            var removed = OwnedSubtree(position.Child).ToArray();
            if (HasExternalReference(removed))
            {
                throw new InvalidOperationException("Clear references to this selection before deleting it.");
            }
            RemoveMenuChild(menu, captured, removed, edit);
            RecordEdit(session => session.ReplayReinsert(captured, removed, null),
                session => session.ReplayRemove(captured, removed, null));
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
        return default;
    }

    private void VerifyMenuReplay(MenuCollection collection, MenuValueEdge[]? edges, object[] expected)
    {
        if (edges is null || edges.Any(edge => ReadMenuEdgeRevision(edge.Child, edge.Owner) != edge.Revision) ||
            !SameMenuOrder(DeclaredChildren(collection.Owner, collection.Member), expected))
        {
            throw new StaleHistoryException("The authored menu owner or saved order changed.");
        }
        var current = CaptureMenuEdit(collection, trackSelection: false);
        if (!SameMenuEdges(current.Edges, edges))
        {
            throw new StaleHistoryException("The menu no longer has its original authored owner.");
        }
    }

    private static int MenuReinsertionIndex(MenuCollection collection, OwnedPosition position)
    {
        if (position.With is object[] saved &&
            Array.FindIndex(saved, item => ReferenceEquals(item, position.Child)) + 1 is var next && next < saved.Length)
        {
            return LiveIndex(collection.Owner, (IDesignItems)collection.Member, saved[next]);
        }
        return collection.Items.Count;
    }

    private void AddMenuStructureCommands(object selected)
    {
        if (selected is not (Menu or MenuBar or MenuItem or Separator)) { return; }
        var actions = new StackPanel { HorizontalAlignment = Alignment.Stretch };
        var submenu = selected is MenuItem && _submenuSelection is { Edges: not null, Live: not null } basis ? basis : null;
        var target = (object?)submenu?.Live ?? selected;
        if (MenuCollectionOf(target, target is Menu ? _menuControls : _menuBarControls) is { } menu)
        {
            Add(menu.Owner is MenuBar ? "Add title" : "Add item", "AppendMenuItem", () => Append(menu, separator: false));
            if (menu.Owner is Menu) { Add("Add separator", "AppendMenuSeparator", () => Append(menu, separator: true)); }
        }
        if (_menuSelection is { Edges: not null } && FindOwner(selected) is { } position &&
            MenuCollectionOf(position.Owner, position.Member) is { } collection)
        {
            var order = DeclaredChildren(collection.Owner, collection.Member);
            int index = Array.FindIndex(order, item => ReferenceEquals(item, selected));
            if (collection.Owner is Menu)
            {
                var parent = FindOwner(collection.Owner)?.Owner ?? collection.Owner;
                Add("Back to menu", "InspectMenuOwner", () => SelectFromUser(parent));
            }
            if (index > 0) { Add("Move up", "MoveMenuItemUp", () => MoveMenuSelection(collection, (Control)selected, -1)); }
            if (index >= 0 && index + 1 < order.Length)
            {
                Add("Move down", "MoveMenuItemDown", () => MoveMenuSelection(collection, (Control)selected, 1));
            }
            Add("Delete item", "DeleteMenuItem", () => _showing.Application.Boundary.Observe(DeleteSelection()));
        }
        if (actions.Controls.Count != 0) { _properties.Controls.Add(actions); }
        else { actions.Dispose(); }

        void Append(MenuCollection collection, bool separator)
        {
            if (submenu is not null) { VerifySubmenuStart(submenu); }
            AppendMenuChild(collection, separator);
        }

        void Add(string text, string name, Action perform)
        {
            var button = new Button { Text = text, Name = name, Style = ButtonStyle.Secondary };
            button.Click += (_, _) => RunInlineMenuAction(selected, actions, name, perform);
            actions.Controls.Add(button);
        }
    }

    private ValueTask RunInlineMenuAction(object selected, StackPanel actions, string name, Action perform)
    {
        if (!IsActive || !ReferenceEquals(_selected, selected) || actions.Parent != _properties ||
            !TryFinishInspectorDrafts() || actions.Parent != _properties) { return default; }
        try
        {
            VerifyMenuSelection();
            perform();
        }
        catch (InvalidOperationException failure) { if (IsActive) { _status.Text = failure.Message; } }
        if (IsActive && actions.Parent != _properties)
        {
            FocusInspectorContent(ReferenceEquals(_selected, selected) ? name : null);
        }
        return default;
    }

    private void AppendMenuChild(MenuCollection menu, bool separator)
    {
        Control? child = null;
        Menu? submenu = null;
        try
        {
            var edit = CaptureMenuEdit(menu);
            DesignTable table = separator ? Separator.DesignInfo : MenuItem.DesignInfo;
            child = (Control)table.CreateInstance();
            if (child is MenuItem item)
            {
                item.Text = menu.Owner is MenuBar ? "New menu" : "New item";
                if (menu.Owner is MenuBar)
                {
                    submenu = (Menu)Menu.DesignInfo.CreateInstance();
                    item.Submenu = submenu;
                }
            }
            var inserted = TryInsertMenuChild(menu, child, null, edit, out var failure) ??
                throw new InvalidOperationException(failure?.Message ?? "The menu item was not retained.", failure);
            if (submenu is not null && (!ReferenceEquals(((MenuItem)child).Submenu, submenu) || submenu.IsDisposingOrDisposed))
            {
                throw new InvalidOperationException("The application changed the new title's submenu.");
            }
            _document.Add(child, table);
            RecordDeclaredValues(child, table);
            RecordInitialContent(child, table);
            if (submenu is null) { FinishInsertion(inserted, [child]); }
            else
            {
                _document.Add(submenu, Menu.DesignInfo);
                RecordDeclaredValues(submenu, Menu.DesignInfo);
                RecordInitialContent(submenu, Menu.DesignInfo);
                FinishInsertion(inserted, [child, submenu]);
            }
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (child is { Parent: null, Window: null, LogicalToolTipOwner: null }) { child.Dispose(); }
            if (submenu is { Parent: null, Window: null, OwnerItem: null } && !submenu.IsDisposingOrDisposed) { submenu.Dispose(); }
            if (IsActive) { _status.Text = failure.Message; }
        }
    }

    private void MoveMenuSelection(MenuCollection menu, Control selected, int offset)
    {
        try
        {
            var edit = CaptureMenuEdit(menu);
            int from = Array.FindIndex(edit.Saved, item => ReferenceEquals(item, selected));
            if (from < 0) { throw new InvalidOperationException("The selected menu item has left its owner."); }
            int to = from + offset;
            if (to < 0 || to >= edit.Saved.Length) { return; }
            var neighbor = (Control)edit.Saved[to];
            var saved = (object[])edit.Saved.Clone();
            (saved[from], saved[to]) = (saved[to], saved[from]);
            ApplyMenuOrder(edit, selected, neighbor, saved);
            var edges = edit.Edges;
            var before = edit.Saved;
            RecordEdit(session => session.ReplayMenuOrder(menu, edges, selected, neighbor, saved, before),
                session => session.ReplayMenuOrder(menu, edges, selected, neighbor, before, saved));
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
    }

    private void ReplayMenuOrder(MenuCollection menu, MenuValueEdge[] edges, Control selected, Control neighbor,
        object[] expected, object[] desired)
    {
        VerifyMenuReplay(menu, edges, expected);
        ApplyMenuOrder(CaptureMenuEdit(menu, trackSelection: false), selected, neighbor, desired);
    }

    private void ApplyMenuOrder(MenuEdit edit, Control selected, Control neighbor, object[] saved)
    {
        var menu = edit.Collection;
        int from = Array.FindIndex(edit.Live, item => ReferenceEquals(item, selected));
        int to = Array.FindIndex(edit.Live, item => ReferenceEquals(item, neighbor));
        var desired = (Control[])edit.Live.Clone();
        (desired[from], desired[to]) = (desired[to], desired[from]);
        menu.Owner.MovePublicChild(from, to);
        if (Math.Abs(from - to) > 1)
        {
            // Swap the two authored positions without shifting any intervening application-owned rows.
            menu.Owner.MovePublicChild(to - Math.Sign(to - from), from);
        }
        VerifyMenuEdit(edit, desired);
        _document.RecordContent(menu.Owner, menu.Member, saved);
        _status.Text = string.Empty;
        RefreshTree();
        Select(selected);
        _ = _tree.Focus();
    }

    private sealed record MenuCollection(Control Owner, DesignMember Member, ControlCollection Items);
    private sealed record MenuSelection(Control Control, MenuValueEdge[]? Edges);
    private sealed record MenuEdit(MenuCollection Collection, MenuValueEdge[] Edges, object[] Saved, Control[] Live,
        int[] Revisions, long? Selection);
}
