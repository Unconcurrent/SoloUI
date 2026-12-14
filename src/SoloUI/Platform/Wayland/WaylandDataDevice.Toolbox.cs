using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandDataDevice
{
    private readonly WaylandToolboxOffers<WaylandToolboxOffer> _toolboxOffers;

    private void EnterToolbox(WaylandDataSource source, WaylandInputSurface surface, WaylandDataOffer offer, uint serial, PointF position)
    {
        if (offer.HasToolboxMime && surface.Events is WaylandSurfaceEvents { ToolboxHost: { } host } &&
            source.Toolbox is { } toolbox && toolbox.Receipt.AimedAt(host))
        {
            var target = new WaylandToolboxOffer(_connection, source, surface, host, offer, serial, position);
            _toolboxOffers.Enter(target);
            if (!target.Probe()) { _ = offer.Accept(serial, DragEffects.None); }
        }
        else
        {
            RefuseHover(offer, serial);
        }
    }

    private void AuthenticateToolbox(WaylandDataSource source, int descriptor)
    {
        if (ReferenceEquals(_drag, source) && _toolboxOffers.Hover is { } target &&
            ReferenceEquals(target.Source, source) && target.Target.IsRegistered(_context.Surfaces))
        {
            target.Authenticate(source, descriptor);
        }
    }

    private void CancelReleasedToolboxPress(InputOrigin press)
    {
        if (_drag?.Toolbox is { } toolbox && toolbox.Press == press)
        {
            // A real wl_pointer release of this press indicates that the compositor kept the ordinary implicit grab.
            // An accepted DnD grab ends through the data device and data source, even after crossing other clients.
            _toolboxOffers.Leave();
            _toolboxOffers.FinishDelivery();
            _drag.Dispose();
        }
    }

    private void PumpToolbox()
    {
        if (_drag is not { Toolbox: { } toolbox } source) { return; }

        if (_toolboxOffers.Delivery is { } target)
        {
            if (target.Settled && !source.Finished)
            {
                target.Finish();
                _toolboxOffers.FinishDelivery();
            }
            else if (source.Finished || !toolbox.Receipt.IsLive || !target.Target.IsRegistered(_context.Surfaces))
            {
                _toolboxOffers.FinishDelivery();
            }
        }

        if (source.Finished || !toolbox.Receipt.IsLive || !toolbox.Origin.IsRegistered(_context.Surfaces))
        {
            _toolboxOffers.Leave();
            RetireRefusedHover();
            source.Dispose();
        }
    }

    private void RetireToolboxOffer(WaylandToolboxOffer target)
    {
        _offers.Remove(target.OfferHandle);
        target.Dispose();
    }
}
