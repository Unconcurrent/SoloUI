using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed partial class WaylandPopupAdapter : WaylandSurfaceAdapter, IPlatformPopup
{
    private WaylandPopup _popup;
    private readonly WaylandSurfaceAdapter _parent;
    private WaylandSurfaceAdapter _nativeParent;
    private PointF _nativeOffset;
    private RectangleF _logicalBounds;
    private bool _hasPlacement;
    private bool _parentChanged;
    private bool _dismissedForParent;
    private PopupPlacement _placement;
    private readonly WaylandSeat? _grabSeat;
    private readonly uint _grabSerial;
    private bool _recreating;
    private bool _captureLostPending;
    private bool _contentLostPending;
    private bool _frameRequested;

    private WaylandPopupAdapter(WaylandPlatform platform, WaylandSurfaceAdapter parent,
        WaylandSurfaceEvents events, WaylandPopup popup, in PopupPlacement placement,
        WaylandSurfaceAdapter nativeParent, PointF nativeOffset, WaylandSeat? grabSeat, uint grabSerial)
        : base(platform, events)
    {
        _popup = popup;
        _parent = parent;
        _nativeParent = nativeParent;
        _nativeOffset = nativeOffset;
        _placement = placement;
        _grabSeat = grabSeat;
        _grabSerial = grabSerial;
        events.BeforeConfiguration = RecreatedConfiguration;
        events.TranslatePlacement = PlacementFromNative;
        Register(popup);
    }

    internal override IWaylandPopupParent Native => _popup;

    internal override WaylandProxy Surface => _popup.Surface;

    internal override float Scale => _popup.Scale;

    internal override bool HasLiveStorage => _popup.HasLiveStorage;

    internal override PlatformException? Failure => _popup.Failure;

    public override int BufferCount => _popup.BufferCount;

    internal WaylandSurfaceAdapter Toplevel => _parent is WaylandPopupAdapter popup ? popup.Toplevel : _parent;

    internal bool IsRecreating => _recreating;

    internal static Result<IPlatformPopup, PlatformException> Create(WaylandPlatform platform,
        IPlatformSurface owner, in PopupPlacement placement, InputOrigin origin, WaylandSurfaceEvents events)
    {
        if (owner is not WaylandSurfaceAdapter parent || parent.Platform != platform || parent.IsDisposed)
        {
            return new(new PlatformException("The popup owner is not a live surface on this Wayland connection."));
        }

        if (!parent.Native.IsMapped || platform.IsRebuildingPopupStack(parent))
        {
            return new(new PlatformException("The native popup stack is not ready to show another popup."));
        }

        WaylandSeat? grabSeat = null;
        uint grabSerial = 0;
        if (placement.GrabsInput)
        {
            grabSeat = platform.FindOriginSeat(parent, origin, WaylandInputAuthority.Popup, out grabSerial);
            if (grabSeat is null)
            {
                return new(new PlatformException("Wayland has no live grab authority for this popup owner."));
            }
        }

        var nativeParent = ResolveNativeParent(parent, placement.GrabsInput, out PointF offset);
        var translated = Translate(placement, offset);
        nint seat = grabSeat?.Proxy.Handle ?? 0;
        var created = WaylandPopup.CreateShown(platform.Desktop.Globals, nativeParent.Native, translated, seat, grabSerial, events);
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        var adapter = new WaylandPopupAdapter(platform, parent, events, created.Value, placement,
            nativeParent, offset, grabSeat, grabSerial);
        if (placement.TracksOpeningPress && adapter.Input is { } input)
        {
            input.PopupOpeningPress = (parent.InputHandle, origin);
        }
        return new(adapter);
    }

    public Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _ = WaylandPopupGeometry.Create(placement, _parent.Native.LogicalSize);
        bool changedGrab = placement.GrabsInput != _placement.GrabsInput;
        if (_recreating)
        {
            _placement = placement;
            return default;
        }

        if (_popup.DesktopSurface.Version < 3 || changedGrab)
        {
            Platform.RecreatePopup(this);
            _placement = placement;
            return default;
        }

        var result = _popup.Reposition(Translate(placement, _nativeOffset));
        if (result.IsSuccess)
        {
            _placement = placement;
        }
        return result;
    }

    internal void PrepareRecreation()
    {
        if (!_recreating)
        {
            Platform.DetachInput(this);
            _popup.Dispose();
            _recreating = true;
            _captureLostPending = true;
        }
    }

    public override void RequestFrame()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_parentChanged)
        {
            return;
        }

        _frameRequested = true;
        if (!_recreating)
        {
            _popup.RequestFrame();
        }
    }

    public override bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return !_recreating && !_parentChanged && _popup.TryPresent(presentation, pixels);
    }

    internal override void EmitPending()
    {
        if (_parentChanged)
        {
            EmitInvalidatedShowing();
            return;
        }

        if (_captureLostPending)
        {
            _captureLostPending = false;
            Events.PointerCaptureLost();
        }

        if (_recreating && !_popup.HasLiveStorage && _parent.Native.IsMapped && Platform.CanRecreate(this))
        {
            _nativeParent = ResolveNativeParent(_parent, _placement.GrabsInput, out _nativeOffset);
            if (!_nativeParent.Native.IsMapped)
            {
                return;
            }

            nint seat = _grabSeat is { Proxy.IsBound: true } ? _grabSeat.Proxy.Handle : 0;
            if (_placement.GrabsInput && (seat == 0 || !_nativeParent.Native.CanGrabChildPopup))
            {
                _parentChanged = true;
                EmitInvalidatedShowing(new PlatformException("Wayland could not restore the popup grab."));
                return;
            }

            var translated = Translate(_placement, _nativeOffset);
            var created = WaylandPopup.CreateShown(Platform.Desktop.Globals, _nativeParent.Native, translated, seat, _grabSerial, Events);
            if (!created.IsSuccess)
            {
                _parentChanged = true;
                EmitInvalidatedShowing(created.Error);
                return;
            }

            // No new native image is allocated until the old role's buffers
            // have all been released, so repeated moves cannot grow retirees.
            _popup = created.Value;
            _recreating = false;
            _contentLostPending = true;
            RegisterReplacement(_popup);
            if (_frameRequested)
            {
                _popup.RequestFrame();
            }
        }

        if (!_recreating)
        {
            _popup.EmitPending();
        }
    }

    internal override void OutputsChanged()
    {
        if (!_recreating)
        {
            _popup.OutputsChanged();
        }
    }

    internal override void ReleaseAfterDisconnect() => _popup.ReleaseAfterDisconnect();

    protected override void DisposeNative() => _popup.Dispose();

    private void EmitInvalidatedShowing(PlatformException? refusal = null)
    {
        if (!_dismissedForParent)
        {
            _dismissedForParent = true;
            Events.Dismissed(refusal);
        }
    }

    private void RecreatedConfiguration()
    {
        if (_hasPlacement)
        {
            Platform.PopupParentChanged(this);
        }

        if (_contentLostPending)
        {
            _contentLostPending = false;
            // Native configure has completed; core can safely present its
            // retained image now, even if its logical configuration is equal.
            Events.NativeContentLost();
        }
    }
}
