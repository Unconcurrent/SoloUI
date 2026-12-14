using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _submenuSlot =
        MenuItem.DesignInfo.Members.Single(member => member.Name == nameof(MenuItem.Submenu));
    private SubmenuBasis? _submenuSelection;

    private SubmenuBasis? CaptureSubmenuSelection(object selected)
    {
        var title = selected as MenuItem;
        if (selected is Menu && FindOwner(selected) is { Owner: MenuItem parent } edge && edge.Member == _submenuSlot)
        {
            title = parent;
        }
        return title is null ? null : ReadSubmenuBasis(title, _menuSelectionRevision);
    }

    private SubmenuBasis ReadSubmenuBasis(MenuItem title, long? selection)
    {
        List<MenuValueEdge> path = [];
        var edges = IsLiveMenuChildOwner(title, path, menuStructure: true) ? path.ToArray() : null;
        return new(title, edges, title.SubmenuRevision, title.Submenu, title.Submenu?.LogicalOwnerRevision,
            _document.Relationship(title, _submenuSlot), selection);
    }

    private void AddSubmenuCommands(object selected)
    {
        if (selected is not MenuItem || _submenuSelection is not { Edges: not null } basis) { return; }
        var actions = new StackPanel { HorizontalAlignment = Alignment.Stretch };
        Add(basis.Live is null ? "Add submenu" : "Replace submenu", "EditSubmenu", () => InstallSubmenu(basis, ChosenSubmenuTable()));
        if (basis.Live is not null) { Add("Clear submenu", "ClearSubmenu", () => ClearSubmenu(basis)); }
        _properties.Controls.Add(actions);

        void Add(string text, string name, Action perform)
        {
            var button = new Button { Name = name, Text = text, Style = ButtonStyle.Ghost };
            button.Click += (_, _) => RunInlineMenuAction(selected, actions, name, perform);
            actions.Controls.Add(button);
        }
    }

    private bool IsSubmenuFactory(DesignTable table) =>
        _catalog.Toolbox.Any(entry => ReferenceEquals(entry.Table, table) && typeof(Menu).IsAssignableFrom(entry.Type));

    private DesignTable ChosenSubmenuTable() =>
        ReadToolboxChoice() is { } selected && typeof(Menu).IsAssignableFrom(selected.Type) ? selected.Table : Menu.DesignInfo;

    private bool UsesEmptySubmenuCard(DesignCatalog.ToolboxEntry entry) =>
        ReferenceEquals(entry.Table, Menu.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null;

    private SemanticToolboxTarget? ReadToolboxSubmenuTarget(Control hit)
    {
        if (hit is not MenuItem { Parent: MenuBar, Submenu: null } title || title.Surface != _original.Surface ||
            !IsLiveAuthoringOwner(title) || _document.Relationship(title, _submenuSlot)?.Value is not null ||
            ReadEmptyToolboxCard(title, "Menu") is not { } cue) { return null; }
        return new(title, _submenuSlot, null, title.Attachment, title.SubmenuRevision, 0, cue.LogicalCard, ContextMenuCue: cue);
    }

    private bool PlaceToolboxSubmenu(DesignSurface surface, Control hit, PointF point, Func<bool> isCurrent)
    {
        if (ReadToolboxSubmenuTarget(hit) is not { Owner: MenuItem title } target || !isCurrent() ||
            surface.HitTest(point) is not { } current || ReadToolboxSubmenuTarget(current) != target)
        {
            _status.Text = "Choose a visible menu bar item with a vacant submenu.";
            return false;
        }
        return InstallSubmenu(ReadSubmenuBasis(title, _menuSelectionRevision), Menu.DesignInfo);
    }

    private bool? TryPlaceSubmenuAt(DesignTable table, Control hit)
    {
        if (!IsSubmenuFactory(table)) { return null; }
        for (Control? owner = hit; owner is not null; owner = owner.Parent)
        {
            if (owner is not MenuItem title || !_document.IsIncluded(title)) { continue; }
            var basis = ReadSubmenuBasis(title, _menuSelectionRevision);
            if (basis.Live is not null)
            {
                _status.Text = "Use Replace submenu for an occupied slot.";
                return false;
            }
            return InstallSubmenu(basis, table);
        }
        return null;
    }

    private bool InstallSubmenu(SubmenuBasis basis, DesignTable table, Func<Menu?, bool>? popupAdmission = null)
    {
        Menu? candidate = null;
        PopupSubmenuDraft? provisional = null;
        try
        {
            VerifyPopupSubmenuAdmission(popupAdmission, null);
            VerifySubmenuStart(basis);
            var removed = ReadSubmenuRemoval(basis);
            candidate = table.CreateInstance() as Menu ?? throw new InvalidOperationException("Choose a Menu factory.");
            if (_document.Find(candidate) is not null) { throw new InvalidOperationException("Choose a new submenu."); }
            VerifyEmptySubmenuFactory(candidate, table);
            VerifySubmenuRelations(ReadInitialContent(candidate, table).ToArray(), removed, [candidate]);
            if (popupAdmission is not null) { provisional = PopupSubmenuDraft.Capture(candidate, table); }
            VerifyPopupSubmenuAdmission(popupAdmission, null);
            var change = AssignSubmenu(basis, candidate, removed);
            VerifyPopupSubmenuAdmission(popupAdmission, candidate);
            var declarations = ReadSubmenuDeclarations(candidate, table);
            var relations = ReadInitialContent(candidate, table).ToArray();
            if (provisional is { } draft && !draft.Matches(candidate, table))
            {
                throw new InvalidOperationException("The application changed the provisional submenu during layout.");
            }
            VerifyEmptySubmenuFactory(candidate, table);
            VerifySubmenuPublication(change, relations, [candidate]);
            _document.Add(candidate, table);
            _document.Declarations.AddRange(declarations);
            foreach (var relation in relations) { _document.RestoreContent(candidate, relation.Member, relation); }
            RecordSubmenuChange(change, [candidate]);
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (provisional is { } draft) { RollBackPopupSubmenu(basis, candidate, draft, table); }
            if (candidate is { LogicalOwnerRevision: 0 } &&
                _document.Find(candidate) is null && IsFreeSubmenu(candidate)) { candidate.Dispose(); }
            ReportSubmenuRefusal(failure);
            return false;
        }
    }

    private static void VerifyPopupSubmenuAdmission(Func<Menu?, bool>? admission, Menu? installed)
    {
        if (admission?.Invoke(installed) == false)
        {
            throw new InvalidOperationException("The original popup submenu destination has changed.");
        }
    }

    private void RollBackPopupSubmenu(SubmenuBasis basis, Menu? provisional, PopupSubmenuDraft draft, DesignTable table)
    {
        if (provisional is not { LogicalOwnerRevision: 1, IsDisposingOrDisposed: false, ShowingPopup: null } ||
            _document.Find(provisional) is not null || basis.Title.IsDisposingOrDisposed ||
            basis.Title.SubmenuRevision != basis.Revision + 1 || !ReferenceEquals(basis.Title.Submenu, provisional) ||
            basis.Edges is not { } edges || edges.Any(edge => ReadMenuEdgeRevision(edge.Child, edge.Owner) != edge.Revision) ||
            !draft.Matches(provisional, table)) { return; }
        basis.Title.Submenu = null;
        if (provisional.LogicalOwnerRevision == 2 && IsFreeSubmenu(provisional)) { provisional.Dispose(); }
    }

    private readonly record struct PopupSubmenuDraft(
        List<DesignDeclaration> Declarations, int ParentRevision, int ChildrenRevision, uint ContextMenuRevision, long ToolTipRevision)
    {
        internal static PopupSubmenuDraft Capture(Menu menu, DesignTable table) =>
            new(ReadSubmenuDeclarations(menu, table), menu.ParentRevision, menu.PublicChildrenRevision,
                menu.ContextMenuRevision, menu.DesignToolTipRevision);

        internal bool Matches(Menu menu, DesignTable table) =>
            menu is { IsDisposingOrDisposed: false, ShowingPopup: null, Parent: null } && menu.Controls.Count == 0 &&
            menu.ParentRevision == ParentRevision && menu.PublicChildrenRevision == ChildrenRevision &&
            menu.ContextMenuRevision == ContextMenuRevision &&
            menu.DesignToolTipRevision == ToolTipRevision &&
            !ReadInitialContent(menu, table).Any(static relation => relation.Value is not null) &&
            ReadSubmenuDeclarations(menu, table).SequenceEqual(Declarations);
    }

    private static void VerifyEmptySubmenuFactory(Menu candidate, DesignTable table)
    {
        for (DesignTable? current = table; current is not null; current = current.BaseTable)
        {
            foreach (var member in current.Members)
            {
                bool hasOwnedContent = member switch
                {
                    IDesignItems items => items.Count(candidate) != 0,
                    IDesignContent { Kind: DesignContentKind.Slot } slot => slot.Read(candidate) is not null,
                    _ => false,
                };
                if (hasOwnedContent)
                {
                    throw new InvalidOperationException("Choose an empty submenu factory, then add its items in the designer.");
                }
            }
        }
    }

    private SubmenuBasis? ReadSubmenuCloneBasis(object owner, DesignMember member)
    {
        if (member != _submenuSlot || owner is not MenuItem title) { return null; }
        if (_submenuSelection is not { } basis || !ReferenceEquals(basis.Title, title))
        {
            throw new InvalidOperationException("Select the original title before pasting a submenu.");
        }
        VerifySubmenuStart(basis);
        if (basis.Live is not null) { throw new InvalidOperationException("Use Replace submenu for an occupied slot."); }
        return basis;
    }

    private static List<DesignDeclaration> ReadSubmenuDeclarations(Menu menu, DesignTable table)
    {
        List<DesignDeclaration> declarations = [];
        for (DesignTable? current = table; current is not null; current = current.BaseTable)
        {
            foreach (var member in current.Members)
            {
                if (member is IDesignValue entry && entry.TryReadDeclared(menu, out object? value))
                {
                    declarations.Add(new(menu, member, value));
                }
            }
        }
        return declarations;
    }

    private ValueTask DeleteSubmenuSelection(OwnedPosition position)
    {
        if (_submenuSelection is { } basis && ReferenceEquals(basis.Title, position.Owner) &&
            ReferenceEquals(basis.Live, position.Child))
        {
            ClearSubmenu(basis);
        }
        else { ReportSubmenuRefusal(new InvalidOperationException("Select the submenu again before clearing it.")); }
        return default;
    }

    private void ClearSubmenu(SubmenuBasis basis)
    {
        try
        {
            VerifySubmenuStart(basis);
            var change = AssignSubmenu(basis, null, ReadSubmenuRemoval(basis));
            VerifySubmenuPublication(change, []);
            RecordSubmenuChange(change, []);
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            ReportSubmenuRefusal(failure);
        }
    }

    private object[] ReadSubmenuRemoval(SubmenuBasis basis)
    {
        var removed = basis.Live is { } current ? OwnedSubtree(current).ToArray() : [];
        VerifySubmenuRemoval(removed);
        return removed;
    }

    private void VerifySubmenuRemoval(object[] removed)
    {
        if (removed.Length != 0 && HasExternalReference(removed))
        {
            throw new InvalidOperationException("Clear references to this submenu before replacing or clearing it.");
        }
    }

    private static bool IsFreeSubmenu(Menu menu) =>
        !menu.IsDisposingOrDisposed && menu is
        { OwnerItem: null, Parent: null, Window: null, Surface: null, ShowingPopup: null, LogicalToolTipOwner: null };

    private static bool PresentsSubmenu(Menu? menu, MenuItem title) => menu is null ||
        !menu.IsDisposingOrDisposed && ReferenceEquals(menu.OwnerItem, title) && IsMenuChildPresentation(menu, title);

    private void VerifySubmenuOwner(SubmenuBasis basis)
    {
        List<MenuValueEdge> edges = [];
        if (basis.Edges is not { } expected || !IsLiveMenuChildOwner(basis.Title, edges, menuStructure: true) ||
            !SameMenuEdges(edges, expected) || basis.Selection is long selection && selection != _menuSelectionRevision)
        {
            throw new InvalidOperationException("The original submenu title or selection changed.");
        }
        if (!ReferenceEquals(_document.Relationship(basis.Title, _submenuSlot), basis.Recorded))
        {
            throw new InvalidOperationException("The saved submenu changed during the edit.");
        }
    }

    private void VerifySubmenuStart(SubmenuBasis basis)
    {
        if (basis.Selection.HasValue) { VerifyMenuSelection(); }
        VerifySubmenuOwner(basis);
        if (basis.Title.SubmenuRevision != basis.Revision || !ReferenceEquals(basis.Title.Submenu, basis.Live) ||
            basis.Live?.LogicalOwnerRevision != basis.LiveAdoption || !ReferenceEquals(basis.Live, basis.Recorded?.Value) ||
            !PresentsSubmenu(basis.Live, basis.Title))
        {
            throw new InvalidOperationException("The authored submenu changed. Select the title again.");
        }
    }

    private SubmenuChange AssignSubmenu(SubmenuBasis basis, Menu? candidate, object[] removed)
    {
        VerifySubmenuStart(basis);
        VerifySubmenuRemoval(removed);
        if (candidate is not null && (candidate is ContextMenu || !IsFreeSubmenu(candidate)))
        {
            throw new InvalidOperationException("The replacement must be an unowned, unmounted Menu.");
        }
        var change = new SubmenuChange(basis, candidate, candidate?.LogicalOwnerRevision, removed);
        try
        {
            basis.Title.Submenu = candidate;
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw new InvalidOperationException("The submenu setter did not complete the edit.", failure);
        }
        VerifySubmenuResult(change);
        return change;
    }

    private void VerifySubmenuResult(SubmenuChange change)
    {
        var basis = change.Before;
        VerifySubmenuOwner(basis);
        if (basis.Title.SubmenuRevision != basis.Revision + 1 || !ReferenceEquals(basis.Title.Submenu, change.Candidate) ||
            change.Candidate?.LogicalOwnerRevision != change.CandidateAdoption + 1 ||
            !PresentsSubmenu(change.Candidate, basis.Title) || !ReleasedSubmenu(basis))
        {
            throw new InvalidOperationException("The application changed submenu ownership during the edit.");
        }
    }

    private static bool ReleasedSubmenu(SubmenuBasis basis) => basis.Live is not { } outgoing ||
        outgoing.LogicalOwnerRevision == basis.LiveAdoption + 1 && IsFreeSubmenu(outgoing);

    private void VerifySubmenuPublication(SubmenuChange change, DesignContentRelation[] relations, object[]? added = null)
    {
        VerifySubmenuResult(change);
        VerifySubmenuRemoval(change.Removed);
        VerifySubmenuRelations(relations, change.Removed, added ?? []);
    }

    private void VerifySubmenuRelations(DesignContentRelation[] relations, object[] removed, object[] added)
    {
        VerifyIncomingContentReferences(relations, removed);
        foreach (var relation in relations)
        {
            if (relation.Value is not { } target ||
                relation.Member is not IDesignContent { Kind: DesignContentKind.Slot or DesignContentKind.Reference } ||
                added.Contains(target, ReferenceEqualityComparer.Instance)) { continue; }
            if (!removed.Contains(target, ReferenceEqualityComparer.Instance) && _document.IsIncluded(target)) { continue; }
            if (_catalog.TryExternalResource(target, out _)) { continue; }
            if (target is Bitmap bitmap && PartialWriter.BitmapReferenceProblem(_document, _catalog, bitmap) is null) { continue; }
            throw new InvalidOperationException("Register the external owner of this reference before persisting it.");
        }
    }

    private void RecordSubmenuChange(SubmenuChange change, object[] added)
    {
        var basis = change.Before;
        var after = new DesignContentRelation(basis.Title, _submenuSlot, change.Candidate);
        PublishSubmenu(basis.Title, after, change.Removed, added);
        var edges = basis.Edges!;
        var before = basis.Recorded;
        var removed = change.Removed;
        var title = basis.Title;
        RecordEdit(session => session.ReplaySubmenu(title, edges, after, before, added, removed),
            session => session.ReplaySubmenu(title, edges, before, after, removed, added));
    }

    private void ReplaySubmenu(MenuItem title, MenuValueEdge[] edges, DesignContentRelation? expected, DesignContentRelation? desired,
        object[] removed, object[] added)
    {
        if (edges.Any(edge => ReadMenuEdgeRevision(edge.Child, edge.Owner) != edge.Revision) ||
            !ReferenceEquals(_document.Relationship(title, _submenuSlot), expected) ||
            !ReferenceEquals(title.Submenu, expected?.Value))
        {
            throw new StaleHistoryException("The original authored submenu or its title changed.");
        }
        if (added.OfType<Control>().Any(control => control.IsDisposingOrDisposed))
        {
            throw new StaleHistoryException("The submenu or one of its authored children has been disposed.");
        }
        var basis = ReadSubmenuBasis(title, selection: null);
        var relations = _document.Content.Where(entry => added.Contains(entry.Instance, ReferenceEqualityComparer.Instance)).ToArray();
        VerifySubmenuRelations(relations, removed, added);
        var change = AssignSubmenu(basis with { Edges = edges }, desired?.Value as Menu, removed);
        VerifySubmenuPublication(change, relations, added);
        PublishSubmenu(title, desired, removed, added);
    }

    private void PublishSubmenu(MenuItem title, DesignContentRelation? recorded, object[] removed, object[] added)
    {
        _document.RestoreContent(title, _submenuSlot, recorded);
        _document.Include(removed, include: false);
        _document.Include(added, include: true);
        _status.Text = string.Empty;
        RefreshTree();
        Select((object?)title.Submenu ?? title);
        _ = _tree.Focus();
    }

    private void ReportSubmenuRefusal(Exception failure)
    {
        if (IsActive) { _status.Text = failure.Message; }
    }

    private sealed record SubmenuBasis(MenuItem Title, MenuValueEdge[]? Edges, int Revision, Menu? Live, int? LiveAdoption,
        DesignContentRelation? Recorded, long? Selection);
    private sealed record SubmenuChange(SubmenuBasis Before, Menu? Candidate, int? CandidateAdoption, object[] Removed);
}
