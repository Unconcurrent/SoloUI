using System.Drawing;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed class MacPopup(MacPlatform platform, ISurfaceEvents events, MacSurfaceNative native, MacSurface owner,
    bool grabs)
    : MacSurface(platform, events, native.Window, native.View, native.Layer, native.ColorSpace), IPlatformPopup
{
    private bool _dismissed;
    private RectangleF _placed;
    private bool _placementPending;
    private float _cornerRadius;

    internal MacSurface Owner { get; } = owner;
    internal bool GrabsInput { get; } = grabs;
    public bool HasRoundedCorners => _cornerRadius > 0;
    internal InputOrigin OpeningPress { get; private set; }
    protected override bool SystemTitleBar => false;
    protected override WindowState ConfirmedState => WindowState.Normal;
    protected override SizeF SuggestedBounds => SizeF.Empty;
    protected override bool HasSurfaceEvents => _dismissed || _placementPending;

    internal static Result<IPlatformPopup, PlatformException> Create(MacPlatform platform, MacSurface owner,
        in PopupPlacement placement, InputOrigin origin, ISurfaceEvents events)
    {
        if (placement.GrabsInput && !platform.HasPopupAuthority(owner, origin))
        {
            return new(new PlatformException("The AppKit popup grab requires an input event from its live owner."));
        }

        using var pool = new MacAutoreleasePool();
        bool blur = placement.Backdrop.BlurPercent > 0;
        // Every popup has a container view, so a web view can sit beside its SoloUI view.
        var native = MacSurfaceNative.Create(new(0, 0, placement.Size.Width, placement.Size.Height), 0, hostsBackdrop: true);
        if (!native.IsSuccess) { return new(native.Error); }
        var popup = new MacPopup(platform, events, native.Value, owner, placement.GrabsInput);
        if (placement.TracksOpeningPress && owner.PressEvent(origin) != 0) { popup.OpeningPress = origin; }
        bool transferred = false;
        try
        {
            platform.Register(popup);
            Send(popup.NativeWindow, Selector("setIgnoresMouseEvents:"), placement.AcceptsInput ? (byte)0 : (byte)1);
            Send(popup.NativeWindow, Selector("setOpaque:"), (byte)0);
            Send(popup.NativeWindow, Selector("setHasShadow:"), (byte)0);
            Send(popup.NativeWindow, Selector("setBackgroundColor:"), Get(Class("NSColor"), Selector("clearColor")));
            Send(owner.NativeWindow, Selector("addChildWindow:ordered:"), popup.NativeWindow, (nint)1);
            if (blur) { popup.InitializeBackdrop(placement.Backdrop); }
            popup.ApplyPlacement(placement);
            popup.ConfirmVisibility(true);
            Send(popup.NativeWindow, Selector(placement.GrabsInput ? "makeKeyAndOrderFront:" : "orderFront:"), (nint)0);
            transferred = true;
            return new(popup);
        }
        finally
        {
            if (!transferred) { popup.Dispose(); }
        }
    }

    public void SetCornerRadius(float radius)
    {
        if (_cornerRadius == radius) { return; }
        SetRasterCornerRadius(radius, clipsBackdrop: true);
        _cornerRadius = radius;
    }

    public Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        if (!IsShown) { return new(new PlatformException("The AppKit popup showing has ended.")); }
        ApplyPlacement(placement);
        return default;
    }

    private void ApplyPlacement(in PopupPlacement placement)
    {
        var ownerContent = Owner.ContentOnScreen;
        double ownerTop = ownerContent.Origin.Y + ownerContent.Size.Height;
        var screen = Get(Owner.NativeWindow, Selector("screen"));
        var visible = Rect(screen, Selector("visibleFrame"));
        var local = new RectangleF((float)(visible.Origin.X - ownerContent.Origin.X),
            (float)(ownerTop - visible.Origin.Y - visible.Size.Height), (float)visible.Size.Width, (float)visible.Size.Height);
        var placed = MacPopupGeometry.Place(placement, local);
        var screenBounds = new MacRect(ownerContent.Origin.X + placed.Left, ownerTop - placed.Bottom, placed.Width, placed.Height);
        Send(NativeWindow, Selector("setFrame:display:"), screenBounds, (byte)1);
        var confirmed = Rect(NativeWindow, Selector("frame"));
        _placed = new((float)(confirmed.Origin.X - ownerContent.Origin.X),
            (float)(ownerTop - confirmed.Origin.Y - confirmed.Size.Height),
            (float)confirmed.Size.Width, (float)confirmed.Size.Height);
        _placementPending = true;
    }

    internal void Dismiss() => _dismissed = true;

    internal void EndOpeningPress() => OpeningPress = default;

    protected override void DeliverSurfaceEvents()
    {
        if (_placementPending)
        {
            _placementPending = false;
            Events.Placed(_placed);
        }
        if (_dismissed)
        {
            _dismissed = false;
            Events.Dismissed();
        }
    }
}
