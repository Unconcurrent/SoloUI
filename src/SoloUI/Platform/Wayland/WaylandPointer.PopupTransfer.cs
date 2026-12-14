using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandPointer
{
    private WaylandInputSurface? _pendingPressOwner;
    private WaylandInputSurface? _transferredPressOwner;
    private WaylandInputSurface? _retiredPressOwner;
    private WaylandInputSurface? _transferTarget;
    private PointerButtons _transferredSourceButtons;

    // A fresh wl_pointer token on button-up gives that event its own invocation. Keep the original press only when
    // this pointer actually leaves for the registered popup that the same button opened.
    private bool BeginPopupTransfer(uint serial)
    {
        if (_transferredPressOwner is not null || (_buttons & PointerButtons.Left) == 0 || _pressOrigins[0] == InputOrigin.None ||
            !_context.Surfaces.TryGetValue(Focus, out var owner))
        {
            return false;
        }

        foreach (var surface in _context.Surfaces.Values)
        {
            if (surface.PopupOpeningPress == (Focus, _pressOrigins[0]))
            {
                _pendingPressOwner = owner;
                _scroll.Clear();
                Emit(PointerInputKind.Leave, PointerButton.None, serial, WaylandInputAuthority.None, _context.Time.GetTimestamp());
                Focus = 0;
                EnterSerial = 0;
                return true;
            }
        }
        return false;
    }

    private void ArriveForPopupTransfer(nint destination)
    {
        if (_pendingPressOwner is { } owner && _context.Surfaces.TryGetValue(destination, out var showing) &&
            showing.PopupOpeningPress == (owner.Handle, _pressOrigins[0]))
        {
            _pendingPressOwner = null;
            _transferredPressOwner = owner;
            _transferTarget = showing;
            _transferredSourceButtons = _buttons;
        }
        else
        {
            FlushUnfinishedPopupTransfer();
        }
    }

    internal void FlushUnfinishedPopupTransfer()
    {
        if (_pendingPressOwner is { } owner)
        {
            _pendingPressOwner = null;
            ClearPressedButtons();
            NotifyOwnerCaptureLost(owner);
        }

        if (_retiredPressOwner is { } retired)
        {
            _retiredPressOwner = null;
            NotifyOwnerCaptureLost(retired);
        }
    }

    private void EndTransferredPress(bool notify)
    {
        if (_transferredPressOwner is { } owner)
        {
            _transferredPressOwner = null;
            _transferTarget = null;
            _transferredSourceButtons = PointerButtons.None;
            if (notify) { NotifyOwnerCaptureLost(owner); }
            else { _retiredPressOwner = owner; }
        }
    }

    private void DeliverButtonToTransfer(in PointerInput input, WaylandInputSurface target, InputOrigin press)
    {
        if (_transferredPressOwner is not { } source || target != _transferTarget)
        {
            target.Events.Pointer(input);
            return;
        }

        var flag = (PointerButtons)(1 << ((int)input.Button - 1));
        var belongsToSource = input.Kind == PointerInputKind.Up && (_transferredSourceButtons & flag) != 0;
        if (belongsToSource) { _transferredSourceButtons &= ~flag; }
        bool sourceHasButtons = _transferredSourceButtons != PointerButtons.None;
        if (!sourceHasButtons)
        {
            _transferredPressOwner = null;
            _transferTarget = null;
        }

        if (!belongsToSource || input.Button == PointerButton.Left)
        {
            target.Events.Pointer(input with
            {
                ContinuingPress = belongsToSource ? press : InputOrigin.None,
                ContinuingPressHasHeldButtons = belongsToSource ? sourceHasButtons : null,
                CaptureHasHeldButtons = input.Kind == PointerInputKind.Up
                    ? (input.Buttons & ~_transferredSourceButtons) != PointerButtons.None : null,
            });
        }
        else if (source.IsRegistered(_context.Surfaces) && target.PopupPositionInParent is { } offset)
        {
            // The released button was pressed on the parent. Popup coordinates are relative to that same showing.
            source.Events.Pointer(input with
            {
                Position = new PointF(input.Position.X + offset.X, input.Position.Y + offset.Y),
                Origin = InputOrigin.None,
                OutsideSurface = true,
                CaptureHasHeldButtons = sourceHasButtons,
            });
        }
        else
        {
            _transferredPressOwner = null;
            _transferTarget = null;
            _transferredSourceButtons = PointerButtons.None;
            NotifyOwnerCaptureLost(source);
        }
    }

    private void NotifyOwnerCaptureLost(WaylandInputSurface owner)
    {
        if (owner.IsRegistered(_context.Surfaces)) { owner.Events.PointerCaptureLost(); }
    }
}
