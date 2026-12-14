using System.Drawing;

namespace SoloUI;

public partial class Popup
{
    private bool _placed;
    private RectangleF _confirmedPlacement;
    private Control? _showingAnchor;
    private int _showingAnchorAttachment;
    private SurfaceRoot? _showingAnchorSurface;

    private PopupAdjustments _issuedAdjustments;

    internal int AdjustmentsRevision { get; private set; }
    internal int GrabsInputRevision { get; private set; }

    /// <summary>Gets or sets whether the popup takes the keyboard and closes on an outside press; true by default.</summary>
    /// <remarks>Tooltips do not grab. A change applies the next time the popup opens.</remarks>
    public bool GrabsInput
    {
        get => _grabsInput;
        set
        {
            if (!Set(ref _grabsInput, value, Affects.None)) { return; }
            GrabsInputRevision++;
            NotifyPolicyChanged();
        }
    }

    /// <summary>Gets or sets how the system may move the popup to keep it on screen; flip and slide by default.</summary>
    /// <remarks>A change applies the next time the popup opens.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">Set to a value with undefined flags.</exception>
    public PopupAdjustments Adjustments
    {
        get => _adjustments;
        set
        {
            const PopupAdjustments all = PopupAdjustments.Flip | PopupAdjustments.Slide | PopupAdjustments.Resize;
            if ((value & ~all) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown popup adjustments.");
            }

            if (!Set(ref _adjustments, value, Affects.None)) { return; }
            AdjustmentsRevision++;
            NotifyPolicyChanged();
        }
    }

    internal bool IsClosingInChain()
    {
        for (Popup? popup = this; popup is not null; popup = popup._parent)
        {
            if (popup._closing) { return true; }
        }

        return false;
    }

    internal PolicyPlacement? ReadPolicyPlacement() =>
        !_closing && _root is { Host: { Native: not null, IsRetiring: false } showing } root
            ? new(showing, _issuedAdjustments, _openGrabs, root.HoldsKeyboard, _placed ? _confirmedPlacement : null)
            : null;

    internal readonly record struct PolicyPlacement(WindowHost Showing, PopupAdjustments Adjustments,
        bool Grab, bool HoldsKeyboard, RectangleF? ConfirmedBounds);

    internal void ApplyPlaced(WindowHost showing, RectangleF bounds, int revision = 0)
    {
        if (_root?.Host != showing || showing.Native is null || showing.IsRetiring || bounds.IsEmpty ||
            !AcceptsPlacementRevision(revision)) { return; }
        if (_placed && _confirmedPlacement == bounds && _placedRevision == revision) { return; }
        _placed = true;
        _placedRevision = revision;
        _confirmedPlacement = bounds;
        NotifyPolicyChanged();
    }

    private void NotifyPolicyChanged() => OwnerWindow?.ActiveDesignSurface?.PopupPolicyChanged?.Invoke();

    internal Control? HitPlacedPopup(PointF ownerPoint)
    {
        if (!IsOpen || !_placed || _root is not { } root) { return null; }
        if (_showingAnchorSurface?.Root is Window { ActiveDesignSurface: { View.IsZoomed: true } view })
        {
            ownerPoint = view.ToView(ownerPoint);
        }
        var local = new PointF(ownerPoint.X - _confirmedPlacement.X, ownerPoint.Y - _confirmedPlacement.Y);
        for (int index = _children.Count - 1; index >= 0; index--)
        {
            if (_children[index].HitPlacedPopup(local) is { } child) { return child; }
        }
        return _confirmedPlacement.Contains(ownerPoint) ? root.Router.HitPopupPointer(local) : null;
    }

    private static RectangleF DisplayedAnchor(SurfaceRoot surface, RectangleF anchor) =>
        surface.Root is Window { ActiveDesignSurface: { View.IsZoomed: true } view } ? view.ToView(anchor) : anchor;

    internal bool LostAnchorOn(SurfaceRoot oldSurface) =>
        IsOpen && _showingAnchorSurface == oldSurface && _showingAnchor is { } anchor &&
        (anchor.Surface != oldSurface || anchor.Attachment != _showingAnchorAttachment);

    internal bool PresentsBorrowedContent(Control content, Control anchor) =>
        !_closing && _root is { Host: { Native: not null, IsRetiring: false } } root &&
        _borrowedContent == content && content.Parent == this && content.Surface == root &&
        _showingAnchor == anchor && _showingAnchorSurface is { Host: { Native: not null, IsRetiring: false } } parent &&
        anchor.Surface == parent && anchor.Attachment == _showingAnchorAttachment;

    private void RememberAnchor(Control anchor, SurfaceRoot surface)
    {
        _showingAnchor = anchor;
        _showingAnchorAttachment = anchor.Attachment;
        _showingAnchorSurface = surface;
    }

    private void ForgetAnchor()
    {
        RememberPlacement(default);
        _showingAnchor = null;
        _showingAnchorSurface = null;
    }
}
