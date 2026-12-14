using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

// Each native Enter gets a distinct instance. A previous offer or a late proof cannot authorize an arrival.
internal sealed class WaylandToolboxSettlement(object source)
{
    private bool _authenticated;
    private bool _accepted;

    internal bool Dropped { get; private set; }
    internal bool CanNegotiate => _authenticated && !Dropped && !_accepted;

    internal bool Authenticate(object sender, bool exactPipe)
    {
        if (Dropped || _authenticated || !exactPipe || !ReferenceEquals(sender, source)) { return false; }
        _authenticated = true;
        return true;
    }

    internal void Negotiated(DragEffects effect)
    {
        if (CanNegotiate) { _accepted = effect == DragEffects.Copy; }
    }

    internal bool Drop(DragEffects selected)
    {
        if (Dropped) { return false; }
        Dropped = true;
        return _accepted && selected == DragEffects.Copy;
    }
}
