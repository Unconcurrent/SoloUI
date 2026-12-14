using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Text;

internal sealed partial class TextEditingBehavior : IDragCandidate
{
    private PointF _pressPosition;
    private string? _pressText;
    private int _pressAttachment;
    private int _pointerGesture;
    private int _pressCount;
    private bool _pendingSelection;
    private bool _draggingSelection;

    Control IDragCandidate.Owner => _owner;
    DragCandidateKind IDragCandidate.Kind => DragCandidateKind.Selection;

    internal void OnPointer(PointerRouteKind kind, PointerEventArgs e)
    {
        _ = Context;
        Synchronize();
        if (kind == PointerRouteKind.Down)
        {
            if (e.Handled || e.Button != PointerButton.Left || !_client.TextSelectable) { return; }
            _active = false;
            EndSelectionGesture();
            Changed(_state.HasSelection && _state.ClearSelection());
            if (_client.Text.Length == 0 || !_client.TextBounds.Contains(e.GetPosition(_owner))) { return; }
            SurfaceRoot surface = Context;
            if (!surface.Router.RegisterDragCandidate(this, e.Gesture)) { return; }
            _pressPosition = e.WindowPosition;
            _pressText = _client.Text;
            _pressAttachment = _owner.Attachment;
            _pointerGesture = e.Gesture;
            _pressCount = Math.Max(1, e.ClickCount);
            _pendingSelection = true;
            if (_pressCount >= 2 && ClaimAndBegin(e, extend: false)) { e.Handled = true; }
        }
        else if (_draggingSelection && e.Gesture == _pointerGesture)
        {
            if (kind == PointerRouteKind.Move)
            {
                if ((e.Buttons & PointerButtons.Left) == 0) { EndSelectionGesture(); return; }
                e.Handled |= ExtendSelection(e.GetPosition(_owner));
            }
            else if (kind == PointerRouteKind.Up && e.Button == PointerButton.Left)
            {
                _ = ExtendSelection(e.GetPosition(_owner));
                e.Handled = true;
                EndSelectionGesture();
            }
        }
    }

    bool IDragCandidate.OfferMove(PointerEventArgs e) => ClaimAndBegin(e, extend: true);

    void IDragCandidate.CandidateEnded()
    {
        if (_pendingSelection) { EndSelectionGesture(); }
    }

    internal void CaptureEnded()
    {
        // A pending candidate survives the press capture moving to an ancestor's activation; the router ends it separately.
        if (_draggingSelection) { EndSelectionGesture(); }
    }

    private bool ClaimAndBegin(PointerEventArgs e, bool extend)
    {
        if (!_pendingSelection || e.Gesture != _pointerGesture || !PressStillApplies()) { return false; }
        PointF origin = _owner.WindowOrigin;
        PointF press = new(_pressPosition.X - origin.X, _pressPosition.Y - origin.Y);
        if (!IsOverText(press) || !_pendingSelection) { return false; }
        SurfaceRoot surface = Context;
        int gesture = _pointerGesture;
        int count = _pressCount;
        if (!surface.Router.ClaimDrag(this, gesture)) { return false; }

        // Claim callbacks may replace the text, disable selection or retire the surface. Their state always wins.
        if (!_pendingSelection || !PressStillApplies() || _owner.Surface != surface)
        {
            EndSelectionGesture();
            return true;
        }
        if (!BeginSelection(press, count)) { EndSelectionGesture(); return true; }
        _pendingSelection = false;
        _draggingSelection = true;
        _pointerGesture = gesture;
        _pressText = null;
        if (extend) { _ = ExtendSelection(e.GetPosition(_owner)); }
        return true;
    }

    private bool PressStillApplies() => !_released && !_owner.IsDisposingOrDisposed && _owner.CanTakeInput
        && _owner.Attachment == _pressAttachment && _client.TextSelectable
        && string.Equals(_pressText, _client.Text, StringComparison.Ordinal);

    private void ResetPointerOperation(bool preservePendingCandidate = false)
    {
        // A candidate can start on an unfocused label and outlive a plain press focusing its clickable ancestor.
        if (preservePendingCandidate && _pendingSelection) { return; }
        _pendingSelection = _draggingSelection = false;
        _pressPosition = PointF.Empty;
        _pressText = null;
        _pressAttachment = _pointerGesture = _pressCount = 0;
    }
}
