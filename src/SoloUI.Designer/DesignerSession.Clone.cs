using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ClipboardDesign? _clipboard;
    private ClipboardDesign[] _copiedGroup = [];

    private ValueTask CopySelection(bool cut)
    {
        if (IsActive && _selected is { } selected && selected != _original && _document.IsIncluded(selected))
        {
            _copiedGroup = _group.Select(CaptureDesign).ToArray();
            _clipboard = _copiedGroup.Length == 0 ? CaptureDesign(selected) : null;
            if (cut) { return DeleteSelection(); }
        }
        return default;
    }

    private ValueTask DuplicateSelection()
    {
        if (_group.Length > 0) { return PasteGroup(_group.Select(CaptureDesign).ToArray(), true); }
        var selection = _ownedChildSelection;
        if (IsActive && _selected is { } selected && FindOwner(selected) is { Member: IDesignItems } position &&
            _document.IsIncluded(selected))
        {
            if (MenuCollectionOf(position.Owner, position.Member) is { } menu &&
                (position.LiveIndex < 0 || selected is not Control child || !ReferenceEquals(child.Parent, menu.Owner)))
            {
                _status.Text = "The selected menu item has left its owner.";
                return default;
            }
            InsertClone(position.Owner, position.Member, CaptureDesign(selected), selection);
        }
        return default;
    }

    private ValueTask PasteSelection()
    {
        if (_copiedGroup.Length > 0) { return PasteGroup(_copiedGroup, false); }
        var selection = _ownedChildSelection;
        if (IsActive && _clipboard is { } clipboard && _selected is { } selected)
        {
            if (clipboard.Root is Popup)
            {
                InsertClone(_original, _windowPopups, clipboard, selection);
            }
            else if (selected is MenuItem && clipboard.Root is Menu)
            {
                InsertClone(selected, _submenuSlot, clipboard, selection);
            }
            else if (selected is TitleBar && clipboard.Root is Control)
            {
                InsertClone(selected, _titleBarContentSlot, clipboard, selection);
            }
            else if (_document.Find(selected) is { } current &&
                FirstVacantContent(selected, current.Table, clipboard.Root.GetType()) is { } owned)
            {
                InsertClone(selected, owned, clipboard, selection);
            }
            else if (FindOwner(selected) is { Member: IDesignContent content } position &&
                content.ValueType.IsInstanceOfType(clipboard.Root))
            {
                InsertClone(position.Owner, position.Member, clipboard, selection);
            }
        }
        return default;
    }

    private ValueTask PasteGroup(ClipboardDesign[] copies, bool duplicate)
    {
        if (!IsActive || _selected is not Control current) { return default; }
        var destination = !duplicate && _group.Length == 0 &&
            FirstVacantContent(current, current.Design, copies[0].Root.GetType()) is IDesignItems items
            ? (current, (DesignMember)items)
            : FindOwner(current) is { Owner: Control parent, Member: IDesignItems } position
                ? (parent, position.Member) : default;
        if (destination.Item2 is not IDesignItems collection || copies.Any(copy => !collection.ValueType.IsInstanceOfType(copy.Root)))
        {
            _status.Text = "Choose a container that accepts every selected control.";
            return default;
        }
        ApplyTogether(() =>
        {
            var pasted = new List<Control>();
            foreach (var copy in copies)
            {
                int count = _compound?.Count ?? 0;
                InsertClone(destination.Item1, destination.Item2, copy, _ownedChildSelection);
                if (_compound?.Count == count || _selected is not Control clone)
                {
                    throw new InvalidOperationException(_status.Text);
                }
                if (CanPosition(clone)) { SetGeometry(clone, nameof(Control.Location), clone.Location + new System.Drawing.SizeF(8, 8)); }
                pasted.Add(clone);
            }
            SelectControls([.. pasted]);
        });
        return default;
    }

    private ClipboardDesign CaptureDesign(object root)
    {
        var included = new HashSet<object>(OwnedSubtree(root), ReferenceEqualityComparer.Instance);
        return new(root, _document.Objects.Where(item => included.Contains(item.Instance)).ToArray(),
            _document.Declarations.Where(entry => included.Contains(entry.Instance)).ToArray(),
            _document.Content.Where(entry => included.Contains(entry.Instance)).ToArray(),
            _document.Bindings.Where(binding => included.Contains(binding.Instance)).ToArray());
    }

    private void InsertClone(object owner, DesignMember member, ClipboardDesign snapshot, OwnedChildSelection? selection)
    {
        var clones = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var bindings = new List<DesignBinding>();
        object? root = null;
        int? previousParentRevision = null;
        try
        {
            var windowPopup = ReadWindowPopupClone(owner, member);
            var submenu = ReadSubmenuCloneBasis(owner, member);
            var menuEdit = MenuCollectionOf(owner, member) is { } menu ? CaptureMenuEdit(menu) : null;
            var admission = ReadOwnedChildClone(owner, member, selection);
            var slotClone = ReadOwnedSlotClone(owner, member);
            var tableDestination = CaptureTableColumnDestination(owner, member);
            var pagesClone = ReadTabPagesClone(owner, member);
            var treeDestination = CaptureTreeDestination(owner, member);
            bool verifyClone = IsTabCloneMember(member) || treeDestination.HasValue ||
                windowPopup.HasValue || UsesCheckedCloneContent(member);
            PrepareClones(snapshot, clones, verifyClone);
            root = clones[snapshot.Root];
            if (windowPopup is { } popupChange && root is Popup popup)
            {
                InsertWindowPopupClone(popup, popupChange, snapshot, clones, bindings);
                return;
            }
            if (submenu is not null)
            {
                var submenuClone = root as Menu ?? throw new InvalidOperationException("Choose a Menu to paste.");
                if (_document.Find(submenuClone) is not null) { throw new InvalidOperationException("Choose a new submenu."); }
                var change = AssignSubmenu(submenu, submenuClone, []);
                var staged = StageClonePublication(snapshot, clones, bindings);
                VerifyMenuCloneOwnership(snapshot, clones);
                VerifySubmenuPublication(change, []);
                PublishClones(snapshot, clones, bindings, staged);
                RecordSubmenuChange(change, clones.Values.ToArray());
                return;
            }
            previousParentRevision = (root as Control)?.ParentRevision;

            InsertPreparedClone(owner, member, snapshot, clones, bindings, menuEdit, admission,
                slotClone, pagesClone, root, previousParentRevision, tableDestination, treeDestination);
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            foreach (var binding in bindings) { binding.Remove(); }
            if (CanDisposeWindowPopupClone(member, snapshot, clones) && CanDisposeCloneAfterRefusal(member, snapshot, clones) &&
                CanDisposeCheckedClone(member, root, previousParentRevision))
            {
                DisposeDetached(clones);
            }
            _status.Text = failure.Message;
        }
    }

    private static bool CanDisposeCheckedClone(DesignMember member, object? root, int? parentRevision) =>
        !(IsSplitSlot(member) || IsTabCloneMember(member) || UsesCheckedCloneContent(member)) ||
        parentRevision is null || (root as Control)?.ParentRevision == parentRevision;

    private static bool UsesCheckedCloneContent(DesignMember member) =>
        ReferenceEquals(member, _titleBarContentSlot) || ReferenceEquals(member, _windowControls);

    private bool CanDisposeCloneAfterRefusal(DesignMember member, ClipboardDesign snapshot, Dictionary<object, object> clones) =>
        member != _submenuSlot || !clones.TryGetValue(snapshot.Root, out object? root) ||
        root is Menu { LogicalOwnerRevision: 0 } && _document.Find(root) is null;

    private void PrepareClones(ClipboardDesign snapshot, Dictionary<object, object> clones, bool checkFactory)
    {
        foreach (var record in snapshot.Objects)
        {
            var clone = record.Table.CreateInstance();
            if (checkFactory && (_document.Find(clone) is not null || clone is Popup { Attachment: not 0 } ||
                clone is Control control && !IsFreshClone(control)))
            {
                throw new InvalidOperationException("Choose a new control for the content slot.");
            }
            clones.Add(record.Instance, clone);
            if (checkFactory)
            {
                PartialWriter.VerifyEmptyReplacement(record.Table, clone, ReadInitialContent(clone, record.Table).ToArray());
            }
        }
        var objects = snapshot.Objects.ToDictionary(record => record.Instance, ReferenceEqualityComparer.Instance);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var record in snapshot.Objects) { SetupClone(record, snapshot, clones, objects, visited); }
        foreach (var relation in snapshot.Content)
        {
            if (relation.Member is IDesignContent { Kind: DesignContentKind.Reference } reference)
            {
                reference.Assign(clones[relation.Instance], ResolveClone(clones, relation.Value));
            }
        }
    }

    private static bool IsFreshClone(Control control) => !control.IsDisposingOrDisposed &&
        (control is Window window ? window.Host is null : IsDetachedSlotChild(control));

    private void InsertPreparedClone(object owner, DesignMember member, ClipboardDesign snapshot,
        Dictionary<object, object> clones, List<DesignBinding> bindings, MenuEdit? menuEdit,
        OwnedChildCloneAdmission? admission, OwnedSlotClone? slotClone, TabPagesClone? pagesClone, object root, int? previousParentRevision,
        TableColumnDestination? tableDestination, TreeDestination? treeDestination)
    {
        VerifyCheckedClonePublication(member, snapshot, clones);
        VerifyOwnedChildClone(admission, inserted: false);
        VerifyOwnedSlotClone(slotClone);
        VerifyTableColumnDestination(tableDestination);
        VerifyTabPagesClone(pagesClone);
        VerifyTreeDestination(treeDestination);
        var position = TryInsert(owner, member, root, out var failure, menuEdit: menuEdit);
        if (position is null)
        {
            if (menuEdit is null && !IsGuardedContentSlot(member) && !IsTabCloneMember(member) &&
                !ReferenceEquals(member, _windowControls) ||
                (root as Control)?.ParentRevision == previousParentRevision && _document.Find(root) is null)
            {
                DisposeDetached(clones);
            }
            if (IsActive) { _status.Text = failure?.Message ?? "The destination did not retain the control."; }
            return;
        }
        if (menuEdit is not null) { VerifyMenuCloneOwnership(snapshot, clones); }
        VerifyOwnedChildClone(admission, inserted: true);

        var declarations = StageClonePublication(snapshot, clones, bindings);
        VerifyCheckedClonePublication(member, snapshot, clones, declarations);
        VerifyTableColumnDestination(tableDestination, inserted: true);
        VerifyOwnedChildClone(admission, inserted: true);
        VerifyTreeDestination(treeDestination, inserted: true);
        VerifyOwnedSlotClone(slotClone, root, previousParentRevision);
        VerifyTabPagesClone(pagesClone, root, previousParentRevision);
        if (menuEdit is not null && root is Control menuChild && previousParentRevision is int revision)
        {
            VerifyMenuInsertion(menuEdit, menuChild, position.LiveIndex, revision);
            VerifyMenuCloneOwnership(snapshot, clones);
        }
        PublishClones(snapshot, clones, bindings, declarations);
        FinishInsertion(position, clones.Values.ToArray());
        if (failure is not null) { _status.Text = failure.Message; }
    }

    private void VerifyCheckedClonePublication(DesignMember member, ClipboardDesign snapshot,
        Dictionary<object, object> clones, List<DesignDeclaration>? declarations = null)
    {
        if (UsesCheckedCloneContent(member) || IsTreeCollectionMember(member))
        {
            VerifyCheckedClone(snapshot, clones, declarations);
        }
        else { VerifyTabClonePublication(member, snapshot, clones, declarations); }
    }

    private void PublishClones(ClipboardDesign snapshot, Dictionary<object, object> clones, List<DesignBinding> bindings,
        List<DesignDeclaration> declarations)
    {
        foreach (var record in snapshot.Objects) { _document.Add(clones[record.Instance], record.Table); }
        _document.Declarations.AddRange(declarations);
        RecordCloneContent(snapshot, clones);
        _document.Bindings.AddRange(bindings);
        bindings.Clear();
    }

    private List<DesignDeclaration> StageClonePublication(ClipboardDesign snapshot, Dictionary<object, object> clones,
        List<DesignBinding> bindings)
    {
        var declarations = new List<DesignDeclaration>();
        foreach (var record in snapshot.Objects)
        {
            object clone = clones[record.Instance];
            for (DesignTable? table = record.Table; table is not null; table = table.BaseTable)
            {
                foreach (var member in table.Members)
                {
                    if (member is IDesignValue entry && entry.TryReadDeclared(clone, out object? value))
                    {
                        declarations.Add(new(clone, member, value));
                    }
                }
            }
        }
        foreach (var binding in snapshot.Bindings)
        {
            bindings.Add(_catalog.Event(binding.Event).AddPlaceholder(clones[binding.Instance], binding.MethodName));
        }
        return declarations;
    }

    private static void SetupClone(DesignObject record, ClipboardDesign snapshot, Dictionary<object, object> clones,
        Dictionary<object, DesignObject> objects, HashSet<object> visited)
    {
        if (!visited.Add(record.Instance)) { return; }
        object owner = clones[record.Instance];
        DesignDeclaration? ReadDeclaration(DesignMember member) => Array.Find(snapshot.Declarations,
            value => ReferenceEquals(value.Instance, record.Instance) && value.Member == member);
        foreach (var member in PartialWriter.SetupMembers(record.Table, ReadDeclaration))
        {
            if (member is IDesignValue entry)
            {
                if (ReadDeclaration(member) is { } declaration) { entry.SetValue(owner, declaration.Value); }
                continue;
            }

            var relation = Array.Find(snapshot.Content, value => value.Instance == record.Instance && value.Member == member);
            if (relation is null) { continue; }
            if (member is IDesignItems items && relation.Value is IEnumerable<object> children)
            {
                foreach (var child in children)
                {
                    if (!objects.TryGetValue(child, out var owned)) { continue; }
                    SetupClone(owned, snapshot, clones, objects, visited);
                    items.Insert(owner, items.Count(owner), clones[child]);
                }
            }
            else if (member is IDesignContent { Kind: DesignContentKind.Slot } slot)
            {
                if (relation.Value is { } child)
                {
                    if (!objects.TryGetValue(child, out var owned)) { continue; }
                    SetupClone(owned, snapshot, clones, objects, visited);
                    slot.Assign(owner, clones[child]);
                }
                else if (slot.Read(owner) is not null)
                {
                    slot.Assign(owner, null);
                }
            }
        }
    }

    private static object? ResolveClone(Dictionary<object, object> clones, object? value) =>
        value is not null && clones.TryGetValue(value, out var clone) ? clone : value;

    private void RecordCloneContent(ClipboardDesign snapshot, Dictionary<object, object> clones)
    {
        foreach (var relation in snapshot.Content)
        {
            object? value = relation.Value switch
            {
                IEnumerable<object> children when relation.Member is IDesignItems =>
                    children.Where(clones.ContainsKey).Select(child => clones[child]).ToArray(),
                { } single when clones.TryGetValue(single, out object? local) => local,
                _ => relation.Value,
            };
            _document.RecordContent(clones[relation.Instance], relation.Member, value);
        }
    }

    private static void DisposeDetached(Dictionary<object, object> clones)
    {
        foreach (var candidate in clones.Values)
        {
            if (candidate is Control { Parent: null, Window: null, LogicalToolTipOwner: null } control &&
                control is not Menu { OwnerItem: not null }) { control.Dispose(); }
        }
    }

    private static void VerifyMenuCloneOwnership(ClipboardDesign snapshot, Dictionary<object, object> clones)
    {
        foreach (var relation in snapshot.Content)
        {
            var owner = clones[relation.Instance];
            if (relation.Member is IDesignContent { Kind: DesignContentKind.Slot } slot &&
                !ReferenceEquals(slot.Read(owner), ResolveClone(clones, relation.Value)))
            {
                throw new InvalidOperationException("The application changed the new menu item's owned content.");
            }
            if (relation.Member is IDesignItems items && relation.Value is IEnumerable<object> children &&
                !SameMenuOrder(Enumerable.Range(0, items.Count(owner)).Select(index => items.ReadAt(owner, index)),
                    children.Where(clones.ContainsKey).Select(child => clones[child])))
            {
                throw new InvalidOperationException("The application changed the new menu item's children.");
            }
        }
    }

    private sealed record ClipboardDesign(object Root, DesignObject[] Objects, DesignDeclaration[] Declarations,
        DesignContentRelation[] Content, DesignBinding[] Bindings);
}
