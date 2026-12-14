namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _toolTipSlot =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.ToolTip));
    private ToolTipEdge? _toolTipSelection;

    private ToolTipEdge? ReadToolTipSelection(object selected) =>
        selected is Control { LogicalToolTipOwner: { } owner } body
            && ReadToolTipEdge(owner, _toolTipSlot) is { } edge && ReferenceEquals(edge.Recorded?.Value, body)
                ? edge : null;

    private ToolTipEdge? ReadToolTipEdge(object owner, DesignMember member) =>
        ReferenceEquals(member, _toolTipSlot) && owner is Control control
            ? new(control, control.Attachment, control.DesignToolTipRevision, control.ToolTip, _document.Relationship(control, member))
            : null;

    private bool CanDeleteSelectedToolTip(OwnedPosition position)
    {
        if (!ReferenceEquals(position.Member, _toolTipSlot)) { return true; }
        if (_toolTipSelection is { } selection && ReferenceEquals(selection.Body, position.Child) &&
            selection == ReadToolTipEdge(position.Owner, position.Member))
        {
            return true;
        }

        _status.Text = "The tooltip changed. Select its current body before editing.";
        return false;
    }

    private static void VerifyToolTipStart(ToolTipEdge? admission)
    {
        if (admission is { } edge && !ReferenceEquals(edge.Body, edge.Recorded?.Value))
        {
            throw new ToolTipStructureChangedException();
        }
    }

    private void VerifyToolTipResult(ToolTipEdge? admission, Control? expected)
    {
        if (admission is not { } edge) { return; }
        if (!IsActive || _showing.IsRetiring || !IsLiveAuthoringOwner(edge.Owner) ||
            edge.Owner.Attachment != edge.Attachment ||
            edge.Owner.DesignToolTipRevision != unchecked(edge.Revision + 1) ||
            edge.Body is { IsDisposingOrDisposed: true } || expected is { IsDisposingOrDisposed: true } ||
            !ReferenceEquals(edge.Owner.ToolTip, expected) ||
            expected is not null && !ReferenceEquals(expected.LogicalToolTipOwner, edge.Owner) ||
            _document.Relationship(edge.Owner, _toolTipSlot) != edge.Recorded)
        {
            throw new ToolTipStructureChangedException();
        }
    }

    private void VerifyToolTipHistory(OwnedPosition position, int attachment, object? expected)
    {
        var owner = (Control)position.Owner;
        if (owner.Attachment != attachment || ((Control)position.Child).IsDisposingOrDisposed)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        if (!ReferenceEquals(owner.ToolTip, expected) ||
            !ReferenceEquals(_document.Relationship(owner, _toolTipSlot)?.Value, expected))
        {
            throw new StaleHistoryException("The authored tooltip changed outside the designer.");
        }
    }

    private readonly record struct ToolTipEdge(Control Owner, int Attachment, long Revision, Control? Body,
        DesignContentRelation? Recorded);

    private sealed class ToolTipStructureChangedException(Exception? inner = null) :
        InvalidOperationException("The application changed the tooltip during the structure edit.", inner);
}
