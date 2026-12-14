namespace SoloUI.Platform.Wayland;

// wl_pointer.axis_stop ends an axis. Later axis movement is a new native sequence, even when coalesced by Wait.
internal sealed class WaylandFingerScroll
{
    private readonly WheelFingerSequence _sequence = new();
    private WheelAxes _active;

    internal WheelFingerInput Frame(uint source, WheelAxes motion, WheelAxes stop, long stopTimestamp, long arrival)
    {
        if (motion != WheelAxes.None)
        {
            if (_active == WheelAxes.None || source != WaylandScrollFrame.Finger)
            {
                Interrupt();
            }

            if (source == WaylandScrollFrame.Finger) { _active |= motion; }
        }

        var ends = source is WaylandScrollFrame.Finger or uint.MaxValue ? _active & stop : WheelAxes.None;
        _active &= ~ends;
        var movement = source == WaylandScrollFrame.Finger ? motion : WheelAxes.None;
        if (movement == WheelAxes.None && ends == WheelAxes.None) { return default; }
        return new(_sequence, _sequence.Revision, movement, ends, stopTimestamp, arrival);
    }

    internal void Interrupt()
    {
        _active = WheelAxes.None;
        _sequence.Interrupt();
    }

    internal void HoldBegan(nint surface, nint focus)
    {
        if (surface != 0 && surface == focus) { Interrupt(); }
    }
}
