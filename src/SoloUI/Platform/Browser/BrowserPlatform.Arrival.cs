using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlatform
{
    internal enum EventKind
    {
        Configure, Activation, Frame, Pointer, Touch, CaptureLost, Wheel, Key, Text, Appearance, Placed, Dismissed, Drag,
    }

    internal struct Arrival(EventKind kind, BrowserSurface? surface = null)
    {
        internal BrowserWindow? Recipient;
        internal SystemAppearance Appearance;
        internal SurfaceConfiguration Configuration;
        internal PointerInput Pointer;
        internal TouchInput Touch;
        internal DragInput Drag;
        internal WheelInput Wheel;
        internal KeyInput Key;
        internal string? Text;
        internal string? Preedit;
        internal RectangleF Bounds;
        internal int Revision;
        internal int Caret;
        internal TextInputDeliverySequence? Delivery;
        internal TextInputReplacement? Replacement;
        internal bool Flag;

        internal readonly void Deliver(IPlatformEvents platform)
        {
            if (kind == EventKind.Appearance) { platform.AppearanceChanged(Appearance); return; }
            if (surface is not { Disposed: false }) { return; }
            var events = surface.Events;
            switch (kind)
            {
                case EventKind.Configure: events.Configured(Configuration); break;
                case EventKind.Activation:
                    if (Recipient is { Disposed: false } recipient) { events.ActivationTransferred(recipient); }
                    else { events.ActivationChanged(Flag); }
                    break;
                case EventKind.Frame: surface.FrameReady(); break;
                case EventKind.Pointer: events.Pointer(Pointer); break;
                case EventKind.Touch: events.Touch(Touch); break;
                case EventKind.Drag: events.Drag(Drag); break;
                case EventKind.CaptureLost: events.PointerCaptureLost(); break;
                case EventKind.Wheel: events.Wheel(Wheel); break;
                case EventKind.Key: events.Key(Key); break;
                case EventKind.Text:
                    var change = new TextInputChange(0, 0, Caret, Caret, Revision, Replacement);
                    if (Delivery is not { } delivery) { events.TextInput(change, Text, Preedit); break; }
                    events.KeyboardCompositionSequence(delivery, change, Text, Preedit);
                    if (Flag) { events.EndTextDelivery(delivery); }
                    break;
                case EventKind.Placed: events.PlacedForRequest(Bounds, Revision); break;
                case EventKind.Dismissed: events.Dismissed(); break;
            }
        }
    }
}
