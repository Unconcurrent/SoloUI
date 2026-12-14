using SoloUI.Platform.Linux;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

internal sealed unsafe partial class WaylandDataDevice
{
    internal Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        WaylandSurfaceAdapter native, WaylandInputSurface origin, uint serial, InputOrigin press, DragData data, DragEffects allowed)
    {
        allowed &= DragEffects.Copy | DragEffects.Move;
        if (!_proxy.IsBound || _manager.Version < 3 || allowed == DragEffects.None || _drag is { Finished: false })
        {
            return new(new PlatformException("Wayland cannot start a drag with these actions on this data device."));
        }

        WaylandToolboxSource? toolbox = null;
        if (data.Toolbox is { } receipt)
        {
            if (allowed != DragEffects.Copy || !receipt.TryIssue(native, press))
            {
                return new(new PlatformException("The exact Wayland toolbox press has retired."));
            }
            toolbox = new(receipt, data, origin, press, AuthenticateToolbox);
        }
        var payload = toolbox is null ? LinuxDataPayload.Drag(data) : default;
        var created = WaylandDataSource.Create(_connection, _manager, _transfers, payload, allowed, origin.Handle,
            toolbox: toolbox);
        if (!created.IsSuccess)
        {
            return new(new PlatformException("Wayland could not create the drag data source.", created.Error));
        }

        var source = created.Value;
        bool transferred = false;
        try
        {
            WaylandToolboxIcon? icon = null;
            if (toolbox?.Receipt.Visual is { } visual)
            {
                var prepared = WaylandToolboxIcon.Create(native.Platform.Desktop.Globals, visual, native.Scale);
                if (!prepared.IsSuccess) { return new(prepared.Error); }
                source.ToolboxIcon = icon = prepared.Value;
            }

            Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
            arguments[0].Pointer = source.Handle;
            arguments[1].Pointer = origin.Handle;
            arguments[2].Pointer = icon?.Handle ?? 0;
            arguments[3].Unsigned = serial;
            _proxy.Send((uint)WlDataDeviceRequest.StartDrag, arguments);
            icon?.SetVisible(true);
            _drag?.Dispose();
            _drag = source;
            transferred = true;
            return new(source.Completion);
        }
        finally
        {
            if (!transferred)
            {
                source.Dispose();
            }
        }
    }

    private void EnterDrag(WaylandArgument* arguments)
    {
        RetireTarget();
        _toolboxOffers.Leave();
        RetireRefusedHover();
        if (!_offers.TryGetValue(arguments[4].Pointer, out var offer))
        {
            return;
        }

        if (_toolboxOffers.Delivery?.OfferHandle == offer.Handle) { return; }
        if (!_context.Surfaces.TryGetValue(arguments[1].Pointer, out var surface))
        {
            RefuseHover(offer, arguments[0].Unsigned);
            return;
        }

        if (_drag is { Finished: false, Toolbox: not null } source)
        {
            EnterToolbox(source, surface, offer, arguments[0].Unsigned,
                new(arguments[2].Signed / 256f, arguments[3].Signed / 256f));
            return;
        }

        _target = new(_context, surface, offer, arguments[0].Unsigned,
            new(arguments[2].Signed / 256f, arguments[3].Signed / 256f));
        _target.Enter();
    }

    internal void AcceptDrag(nint surface, DragSessionId session, DragEffects effect)
    {
        if (_target is { } target && target.Surface == surface && target.Session == session)
        {
            target.Accept(effect);
        }
    }

    internal void CompleteDrop(nint surface, DragSessionId session, bool accept)
    {
        if (_target is { } target && target.Surface == surface && target.Session == session)
        {
            target.CompleteDrop(accept);
        }
    }

    internal void ForgetSurface(nint surface)
    {
        if (_target?.Surface == surface)
        {
            RetireTarget();
        }

        if (_toolboxOffers.Hover?.Target.Handle == surface) { _toolboxOffers.Leave(); }
        if (_toolboxOffers.Delivery?.Target.Handle == surface) { _toolboxOffers.FinishDelivery(); }

        if (_drag?.Origin == surface)
        {
            _drag.Dispose();
            _drag = null;
        }
    }

    internal void Pump()
    {
        RemoveRetiredClipboardSources();
        PumpToolbox();
        _drag?.Pump();
        if (_target is { } target)
        {
            target.Pump();
            if (target.Finished)
            {
                RetireTarget();
            }
        }

        if (_drag is { Finished: true })
        {
            _drag.Dispose();
            _drag = null;
        }
    }

    private void RefuseHover(WaylandDataOffer offer, uint serial)
    {
        _ = offer.Accept(serial, DragEffects.None);
        // Destroying the current offer can cancel the whole drag. Wait for native leave.
        _refusedHover = offer;
    }

    private void RetireRefusedHover()
    {
        var offer = _refusedHover;
        _refusedHover = null;
        Retire(offer, null);
    }

    private void RetireTarget()
    {
        if (_target is { } target)
        {
            _offers.Remove(target.OfferHandle);
            _target = null;
            target.Dispose();
        }
    }
}
