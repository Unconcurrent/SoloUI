using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static bool IsTabCloneMember(DesignMember member) =>
        ReferenceEquals(member, _tabContentSlot) || ReferenceEquals(member, _tabPagesMember);

    private TabPagesClone? ReadTabPagesClone(object owner, DesignMember member)
    {
        if (!ReferenceEquals(member, _tabPagesMember) || owner is not TabView view) { return null; }
        if (_tabStructureSelection is not { } selection || !ReferenceEquals(selection.View, view) || !IsCurrentTabStructure(selection))
        {
            throw new TabStructureChangedException();
        }
        return new(selection, view.DesignPageMembershipRevision, view.DesignPageOrderRevision,
            _document.Relationship(view, member), _document.Declaration(view, _tabSelectedIndexMember));
    }

    private void VerifyTabPagesClone(TabPagesClone? admission, object? added = null, int? parentRevision = null)
    {
        if (admission is not { } operation) { return; }
        var view = operation.Selection.View;
        int difference = added is null ? 0 : 1;
        if (!IsCurrentTabStructure(operation.Selection) ||
            view.DesignPageMembershipRevision != unchecked(operation.Membership + difference) ||
            view.DesignPageOrderRevision != unchecked(operation.Order + difference) ||
            _document.Relationship(view, _tabPagesMember) != operation.Pages ||
            _document.Declaration(view, _tabSelectedIndexMember) != operation.Selected)
        {
            throw new TabStructureChangedException();
        }
        if (added is TabPage page && (!ReferenceEquals(page.Parent, view) || page.IsDisposingOrDisposed ||
            page.ParentRevision != unchecked(parentRevision + 1)))
        {
            throw new TabStructureChangedException();
        }
    }

    private void VerifyTabClonePublication(DesignMember member, ClipboardDesign snapshot, Dictionary<object, object> clones,
        List<DesignDeclaration>? staged = null)
    {
        if (!IsTabCloneMember(member)) { return; }
        var names = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        foreach (var record in snapshot.Objects) { names.Add(clones[record.Instance], record.Name); }
        foreach (var record in snapshot.Objects)
        {
            object target = clones[record.Instance];
            VerifyTabCloneRelations(record, snapshot, clones, target);
            var declarations = staged?.Where(value => ReferenceEquals(value.Instance, target)).ToList() ?? [];
            if (staged is null) { ReadOwnedReplacementDeclarations(target, record.Table, declarations); }
            var relations = ReadInitialContent(target, record.Table).ToArray();
            _writer.VerifyStagedContent(_document, record.Table, target, declarations, relations, [], names);
        }
    }

    private static void VerifyTabCloneRelations(DesignObject record, ClipboardDesign snapshot,
        Dictionary<object, object> clones, object target)
    {
        for (DesignTable? table = record.Table; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members.OfType<IDesignContent>())
            {
                var expected = Array.Find(snapshot.Content, relation =>
                    ReferenceEquals(relation.Instance, record.Instance) && ReferenceEquals(relation.Member, member))?.Value;
                if (member is IDesignItems items)
                {
                    var children = (expected as IEnumerable<object> ?? []).Where(clones.ContainsKey).Select(child => clones[child]);
                    var actual = Enumerable.Range(0, items.Count(target)).Select(index => items.ReadAt(target, index));
                    if (actual.SequenceEqual(children, ReferenceEqualityComparer.Instance)) { continue; }
                }
                else if (ReferenceEquals(member.Read(target), ResolveClone(clones, expected))) { continue; }
                throw new InvalidOperationException("The application changed the copied content during authoring.");
            }
        }
    }

    private readonly record struct TabPagesClone(TabStructureSelection Selection, int Membership, int Order, DesignContentRelation? Pages,
        DesignDeclaration? Selected);
}
