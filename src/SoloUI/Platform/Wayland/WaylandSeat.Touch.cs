namespace SoloUI.Platform.Wayland;

internal sealed unsafe partial class WaylandSeat
{
    private WaylandTouch? _touch;

    private void UpdateTouch(bool available)
    {
        if (available && _touch is null)
        {
            nint handle = CreateDevice(WlSeatRequest.GetTouch, _connection.Protocols.WlTouch);
            if (handle != 0) { _touch = new(_connection, _context, handle); }
        }
        else if (!available && _touch is { } touch)
        {
            _touch = null;
            touch.Dispose();
        }
    }
}
