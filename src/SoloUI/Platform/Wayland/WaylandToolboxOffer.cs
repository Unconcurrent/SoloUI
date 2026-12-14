using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed class WaylandToolboxOffer(WaylandConnection connection, WaylandDataSource source, WaylandInputSurface target,
    WindowHost host, WaylandDataOffer offer, uint serial, PointF position) : IDisposable
{
    private readonly WaylandToolboxProof _proof = new(connection);
    private readonly WaylandToolboxSettlement _settlement = new(source);
    private PointF _position = position;
    private SynchronousDrop? _arrival;
    private bool _observing;

    internal WaylandDataSource Source => source;
    internal WaylandInputSurface Target => target;
    internal nint OfferHandle => offer.Handle;
    internal bool Dropped => _settlement.Dropped;
    internal bool ValidTarget => source.Toolbox is { } toolbox && toolbox.Receipt.AimedAt(host);
    internal bool Settled => _arrival is { Started: true } or { Refused: true };

    internal bool Probe() => _proof.Request(offer);

    internal void Authenticate(WaylandDataSource sender, int descriptor)
    {
        if (!ValidTarget || !_settlement.Authenticate(sender, _proof.Matches(descriptor))) { return; }
        _proof.Dispose();
        offer.ActionsChanged = Negotiate;
        Negotiate();
        _observing = source.Toolbox?.Receipt.ObservesPosition == true;
        Observe(DragInputKind.Enter);
    }

    private void Negotiate()
    {
        if (_settlement.CanNegotiate)
        {
            _settlement.Negotiated(offer.Accept(serial, ValidTarget ? DragEffects.Copy : DragEffects.None, toolbox: true));
        }
    }

    internal void Motion(PointF point)
    {
        if (Dropped) { return; }
        _position = point;
        Observe(DragInputKind.Over);
    }

    private void Observe(DragInputKind kind)
    {
        if (!_observing || source.Toolbox is not { } toolbox) { return; }
        var input = new DragInput(default, kind, _position, toolbox.Data, DragEffects.Copy, default, DragEffects.Copy);
        host.QueueToolboxObservation(toolbox.Receipt, input);
    }

    internal bool Drop()
    {
        if (!ValidTarget || source.Toolbox is not { } toolbox || !_settlement.Drop(offer.Selected)) { return false; }
        _arrival = new();
        var input = new DragInput(default, DragInputKind.Drop, _position, toolbox.Data, DragEffects.Copy,
            default, DragEffects.Copy, Arrival: _arrival);
        target.Events.Drag(input);
        return true;
    }

    internal void Finish()
    {
        if (_arrival is { Started: true })
        {
            offer.Finish();
        }
    }

    public void Dispose()
    {
        Observe(DragInputKind.Leave);
        _observing = false;
        offer.ActionsChanged = null;
        if (_arrival is { Started: false } arrival) { arrival.Refuse(); }
        _proof.Dispose();
        offer.Dispose();
    }
}
