using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _titleBarContentSlot =
        TitleBar.DesignInfo.Members.Single(static member => member.Name == nameof(TitleBar.Content));

    private static TitleBar? ResolveTitleBarHit(Control? hit) =>
        hit as TitleBar ?? (hit is CaptionButton ? hit.Parent as TitleBar : null);

    private bool? TryPlaceTitleBarContent(DesignTable table, Control hit)
    {
        var title = ResolveTitleBarHit(hit);
        if (title is null) { return null; }
        if (!IsLiveAuthoringOwner(title))
        {
            _status.Text = "Choose an authored TitleBar.";
            return false;
        }
        var basis = ReadOwnedContent(title, _titleBarContentSlot);
        if (basis.Child is not null)
        {
            _status.Text = "Use Replace content for an occupied TitleBar.";
            return false;
        }
        return TryReplaceOwnedContent(basis, table, _ownedContentSelectionRevision);
    }

    private static bool TitleBarSlotMatches(OwnedContentBasis basis, int changes = 0) =>
        basis.TitleBarRevision is not int revision ||
        basis.Owner.PublicChildrenRevision == unchecked(revision + changes);

    private static bool TitleBarSlotResultMatches(OwnedContentBasis basis, Control? child) =>
        TitleBarSlotMatches(basis, (basis.Child is null ? 0 : 1) + (child is null ? 0 : 1));

    private OwnedSlotClone ReadTitleBarClone(object owner)
    {
        if (_ownedContentSelection is not { } basis || !ReferenceEquals(basis.Owner, owner) ||
            !ReferenceEquals(basis.Member, _titleBarContentSlot))
        {
            throw new OwnedContentChangedException();
        }
        VerifyOwnedContentStart(basis);
        if (basis.Child is not null) { throw new InvalidOperationException("Use Replace content for an occupied TitleBar."); }
        return new(basis, _ownedContentSelectionRevision);
    }

    private void VerifyCheckedClone(ClipboardDesign snapshot, Dictionary<object, object> clones,
        List<DesignDeclaration>? staged = null)
    {
        foreach (var record in snapshot.Objects)
        {
            object clone = clones[record.Instance];
            var declarations = staged?.Where(entry => ReferenceEquals(entry.Instance, clone)).ToList() ?? [];
            if (staged is null) { ReadOwnedReplacementDeclarations(clone, record.Table, declarations); }
            var relations = ReadInitialContent(clone, record.Table).ToArray();
            VerifyCheckedCloneContent(record, snapshot, clones, relations);
            var references = relations.Where(relation => relation.Value is null ||
                !clones.Values.Contains(relation.Value, ReferenceEqualityComparer.Instance)).ToArray();
            _writer.VerifyStagedContent(_document, record.Table, clone, declarations, references, []);
        }
    }

    private static void VerifyCheckedCloneContent(DesignObject record, ClipboardDesign snapshot,
        Dictionary<object, object> clones, DesignContentRelation[] relations)
    {
        DesignContentRelation? Saved(DesignMember member) => snapshot.Content.FirstOrDefault(relation =>
            ReferenceEquals(relation.Instance, record.Instance) && ReferenceEquals(relation.Member, member));
        foreach (var relation in relations)
        {
            if (!ReferenceEquals(relation.Value, ResolveClone(clones, Saved(relation.Member)?.Value)))
            {
                throw new OwnedContentChangedException();
            }
        }
        var clone = clones[record.Instance];
        for (DesignTable? table = record.Table; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is not IDesignItems items) { continue; }
                var saved = Saved(member)?.Value as IEnumerable<object> ?? [];
                var expected = saved.Where(clones.ContainsKey).Select(child => clones[child]);
                var live = Enumerable.Range(0, items.Count(clone)).Select(index => items.ReadAt(clone, index));
                if (!SameMenuOrder(live, expected)) { throw new OwnedContentChangedException(); }
            }
        }
    }
}
