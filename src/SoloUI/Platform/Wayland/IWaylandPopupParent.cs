using System.Drawing;

namespace SoloUI.Platform.Wayland;

// Native xdg parent geometry only. Window lifetime ownership and popup control
// trees remain in the framework's existing Window/Popup contracts.
internal interface IWaylandPopupParent
{
    WaylandConnection Connection { get; }

    WaylandProxy DesktopSurface { get; }

    Size LogicalSize { get; }

    uint ConfigureSerial { get; }

    bool IsMapped { get; }

    bool CanGrabChildPopup { get; }
}
