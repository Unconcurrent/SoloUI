namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandPlatform
{
    internal void UpdateTextInput(WaylandInputSurface surface)
    {
        foreach (WaylandSeat seat in Desktop.Seats)
        {
            seat.UpdateTextInput(surface);
        }
    }

}
