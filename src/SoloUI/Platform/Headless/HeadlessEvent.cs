using System.Drawing;

namespace SoloUI.Platform.Headless;

/// <summary>What a queued headless event delivers.</summary>
internal enum HeadlessEventKind
{
    Configured,
    CloseRequested,
    ActivationChanged,
    FrameReady,
    PresentationAvailable,
    NativeContentLost,
    Pointer,
    Touch,
    PointerCaptureLost,
    Wheel,
    Key,
    TextInput,
    Drag,
    Placed,
    Dismissed,
    AppearanceChanged,
    ConnectionLost,
}

/// <summary>
/// One injected or generated event waiting for <see cref="HeadlessPlatform.Wait"/>, as a value so that queuing allocates
/// nothing once the queue has grown.
/// </summary>
internal struct HeadlessEvent
{
    public HeadlessEventKind Kind;
    public HeadlessSurface? Surface;
    public HeadlessSurface? ActivationRecipient;
    public SystemAppearance Appearance;
    public PlatformException? Error;
    public SurfaceConfiguration Configuration;
    public PointerInput Pointer;
    public TouchInput Touch;
    public WheelInput Wheel;
    public KeyInput Key;
    public TextInputChange TextChange;
    public string? Committed;
    public string? Composition;
    public DragInput Drag;
    public RectangleF Bounds;
    public int PlacementRevision;
    public bool Flag;

    public HeadlessEvent(HeadlessEventKind kind, HeadlessSurface? surface)
    {
        Kind = kind;
        Surface = surface;
    }

    /// <summary>Calls the framework sink for this event; events for disposed surfaces are dropped, as no sink runs then.</summary>
    public readonly void Deliver(HeadlessPlatform platform, IPlatformEvents? platformEvents)
    {
        if (Kind is HeadlessEventKind.AppearanceChanged or HeadlessEventKind.ConnectionLost)
        {
            DeliverPlatformEvent(platform, platformEvents);
            return;
        }

        if (Surface is not { IsDisposed: false } surface)
        {
            return;
        }

        var events = surface.Events;
        switch (Kind)
        {
            case HeadlessEventKind.Configured:
                Surface.ApplyConfiguration(Configuration);
                events.Configured(Configuration);
                break;
            case HeadlessEventKind.CloseRequested:
                events.CloseRequested();
                break;
            case HeadlessEventKind.ActivationChanged:
                if (ActivationRecipient is { IsDisposed: false } recipient) { events.ActivationTransferred(recipient); }
                else { events.ActivationChanged(Flag); }
                break;
            case HeadlessEventKind.FrameReady:
                surface.FrameReadyDelivered();
                events.FrameReady();
                break;
            case HeadlessEventKind.PresentationAvailable:
                events.PresentationAvailable();
                break;
            case HeadlessEventKind.NativeContentLost:
                events.NativeContentLost();
                break;
            case HeadlessEventKind.Pointer:
                events.Pointer(Pointer);
                break;
            case HeadlessEventKind.Touch:
                events.Touch(Touch);
                break;
            case HeadlessEventKind.PointerCaptureLost:
                events.PointerCaptureLost();
                break;
            case HeadlessEventKind.Wheel:
                events.Wheel(Wheel);
                break;
            case HeadlessEventKind.Key:
                events.Key(Key);
                break;
            case HeadlessEventKind.TextInput:
                events.TextInput(TextChange, Committed, Composition);
                break;
            case HeadlessEventKind.Drag:
                events.Drag(Drag);
                break;
            case HeadlessEventKind.Placed:
                events.PlacedForRequest(Bounds, PlacementRevision);
                break;
            case HeadlessEventKind.Dismissed:
                events.Dismissed(Error);
                break;
            default:
                throw new InvalidOperationException($"Unknown headless event kind {Kind}.");
        }
    }

    private readonly void DeliverPlatformEvent(HeadlessPlatform platform, IPlatformEvents? platformEvents)
    {
        if (platformEvents is null)
        {
            throw new InvalidOperationException("Start the platform before delivering platform events.");
        }

        if (Kind == HeadlessEventKind.AppearanceChanged)
        {
            platform.ApplyAppearance(Appearance);
            platformEvents.AppearanceChanged(Appearance);
            return;
        }

        platformEvents.ConnectionLost(Error ?? new PlatformException("The connection was lost."));
    }
}
