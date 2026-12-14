using SoloUI.Platform.Linux;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

internal sealed class WaylandSeatContext(
    WaylandProxy seat,
    IReadOnlyDictionary<nint, WaylandInputSurface> surfaces,
    WaylandInputOrigins origins,
    LinuxEventClock eventClock,
    float wheelLines = 3)
{
    internal WaylandProxy Seat { get; } = seat;

    internal IReadOnlyDictionary<nint, WaylandInputSurface> Surfaces { get; } = surfaces;

    internal WaylandInputOrigins Origins { get; } = origins;

    internal TimeProvider Time => EventClock.Time;

    internal LinuxEventClock EventClock { get; } = eventClock;

    internal float WheelLines { get; set; } = wheelLines;
    internal WaylandFingerScroll FingerScroll { get; } = new();

    internal Action<InputOrigin>? DragPressReleased { get; set; }

    internal KeyModifiers Modifiers { get; set; }

    internal uint ClipboardSerial { get; private set; }

    internal bool HasClipboardSerial { get; private set; }

    internal uint ClipboardFocusRevision { get; private set; }

    // Selection offers use the seat's last real key or button event. Routed grabs use Origins instead.
    internal void NoteClipboardInput(uint serial)
    {
        ClipboardSerial = serial;
        HasClipboardSerial = true;
    }

    internal void ForgetClipboardInput()
    {
        HasClipboardSerial = false;
        ClipboardSerial = 0;
        ClipboardFocusRevision++;
    }
}
