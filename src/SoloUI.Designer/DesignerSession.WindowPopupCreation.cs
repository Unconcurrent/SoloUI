using System.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private bool UsesEmptyPopupCard(DesignCatalog.ToolboxEntry entry) =>
        ReferenceEquals(entry.Table, Popup.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null;

    private SemanticToolboxTarget? ReadToolboxPopupTarget(Control hit, PointF point)
    {
        if (!ReferenceEquals(hit, _original) || !IsLiveAuthoringOwner(_original) ||
            ReadEmptyToolboxCard(_original, _popupToolboxTitle, _popupToolboxEmpty, point) is not { } cue) { return null; }
        return new(_original, _windowPopups, null, _original.Attachment, _original.Popups.StructureRevision, 0,
            cue.LogicalCard, ContextMenuCue: cue);
    }

    private bool PlaceToolboxPopup(DesignSurface surface, Control hit, PointF point, Func<bool> isCurrent)
    {
        if (ReadToolboxPopupTarget(hit, point) is not { } target || !isCurrent() ||
            surface.HitTest(point) is not { } current || ReadToolboxPopupTarget(current, point) != target)
        {
            _status.Text = "Choose the visible window background with room to show the popup definition.";
            return false;
        }
        return TryPlaceWindowPopup(Popup.DesignInfo, hit) == true;
    }

    private bool? TryPlaceWindowPopup(DesignTable table, Control hit)
    {
        if (!_catalog.Toolbox.Any(entry => ReferenceEquals(entry.Table, table) && typeof(Popup).IsAssignableFrom(entry.Type)))
        {
            return null;
        }
        if (!ReferenceEquals(hit, _original))
        {
            _status.Text = "Choose the original window background to add a popup.";
            return false;
        }

        Popup? popup = null;
        try
        {
            var change = CaptureWindowPopupChange(trackSelection: true);
            popup = table.CreateInstance() as Popup ?? throw new InvalidOperationException("Choose a registered Popup factory.");
            if (popup.Attachment != 0 || _document.Find(popup) is not null)
            {
                throw new InvalidOperationException("Choose a new popup.");
            }
            List<DesignDeclaration> declarations = [];
            _ = StageWindowPopupFactory(popup, table, declarations);
            var position = InsertWindowPopup(popup, change);
            var relations = StageWindowPopupFactory(popup, table, declarations);
            VerifyWindowPopupInsertion(change, popup, attachment: 0);
            _document.Add(popup, table);
            _document.Declarations.AddRange(declarations);
            foreach (var relation in relations) { _document.RestoreContent(popup, relation.Member, relation); }
            CommitWindowPopupInsertion(position, [popup]);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (popup is { Attachment: 0, OwnerWindow: null, Parent: null, Window: null } &&
                _document.Find(popup) is null)
            {
                popup.Dispose();
            }
            ReportWindowPopupRefusal(failure);
            return false;
        }
    }

    private DesignContentRelation[] StageWindowPopupFactory(Popup popup, DesignTable table, List<DesignDeclaration> declarations)
    {
        declarations.Clear();
        ReadOwnedReplacementDeclarations(popup, table, declarations);
        var relations = ReadInitialContent(popup, table).ToArray();
        _writer.VerifyReplacement(_document, table, popup, declarations, relations, []);
        return relations;
    }

    private WindowPopupChange? ReadWindowPopupClone(object owner, DesignMember member)
    {
        if (member != _windowPopups) { return null; }
        if (!ReferenceEquals(owner, _original) ||
            !ReferenceEquals(_selected, _original) && (_selected is not Popup popup || !IsCurrentWindowPopupSelection(popup)))
        {
            throw new OwnedChildStructureChangedException();
        }
        return CaptureWindowPopupChange(trackSelection: true);
    }

    private void InsertWindowPopupClone(Popup popup, WindowPopupChange change, ClipboardDesign snapshot,
        Dictionary<object, object> clones, List<DesignBinding> bindings)
    {
        int attachment = popup.Attachment;
        VerifyCheckedClone(snapshot, clones);
        var position = InsertWindowPopup(popup, change);
        var declarations = StageClonePublication(snapshot, clones, bindings);
        VerifyCheckedClone(snapshot, clones, declarations);
        VerifyWindowPopupInsertion(change, popup, attachment);
        PublishClones(snapshot, clones, bindings, declarations);
        CommitWindowPopupInsertion(position, clones.Values.ToArray());
    }

    private static bool CanDisposeWindowPopupClone(DesignMember member, ClipboardDesign snapshot, Dictionary<object, object> clones) =>
        member != _windowPopups || !clones.TryGetValue(snapshot.Root, out object? root) || root is Popup { Attachment: 0 };
}
