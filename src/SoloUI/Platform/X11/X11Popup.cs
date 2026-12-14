using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Popup : X11Surface, IPlatformPopup
{
    private readonly X11Surface _owner;
    private readonly X11WindowResources _resources;
    private PopupPlacement _placement;
    private RectangleF _pendingPlacement;
    private bool _placementPending;
    private bool _dismissed;

    private X11Popup(X11Platform platform, X11Surface owner, X11WindowResources resources,
        ISurfaceEvents events, in PopupPlacement placement)
        : base(platform, resources.Window, resources.Graphics, resources.Visual, events)
    {
        _owner = owner;
        _resources = resources;
        GrabsInput = placement.GrabsInput;
        AcceptsInput = placement.AcceptsInput;
        Depth = owner is X11Popup popup ? popup.Depth + 1 : 1;
    }

    internal override X11Surface Owner => _owner;
    internal Rectangle Bounds { get; private set; }
    internal bool GrabsInput { get; }
    private bool AcceptsInput { get; }
    private bool CanRoutePointer => AcceptsInput && Mapped && !IsDisposed && !_dismissed;
    internal int Depth { get; }
    internal X11Popup RootPopup => _owner is X11Popup { GrabsInput: true } parent && GrabsInput ? parent.RootPopup : this;

    internal bool TakesPointerIn(X11Popup root)
    {
        for (X11Surface current = this; current is X11Popup { CanRoutePointer: true } popup; current = popup.Owner)
        {
            if (ReferenceEquals(popup, root)) { return true; }
        }
        return false;
    }

    internal static Result<IPlatformPopup, PlatformException> Create(X11Platform platform, X11Surface owner,
        in PopupPlacement placement, X11Origin? origin, ISurfaceEvents events)
    {
        float scale = owner.Configuration.Scale;
        var size = X11Geometry.PixelSize(placement.Size, SizeF.Empty, SizeF.Empty, scale);
        var connection = platform.Desktop.Connection;
        var created = X11WindowResources.Create(connection, size, popup: true, selectsInput: placement.AcceptsInput);
        if (!created.IsSuccess) { return new(created.Error); }

        var popup = new X11Popup(platform, owner, created.Value, events, placement);
        bool transferred = false;
        try
        {
            var adjusted = popup.Reposition(placement);
            if (!adjusted.IsSuccess) { return new(adjusted.Error); }
            uint kind = platform.Desktop.Atoms[placement.AcceptsInput
                ? "_NET_WM_WINDOW_TYPE_POPUP_MENU" : "_NET_WM_WINDOW_TYPE_TOOLTIP"];
            _ = XcbWindowNative.SetProperty(connection.Handle, 0, popup.Window,
                platform.Desktop.Atoms["_NET_WM_WINDOW_TYPE"], 4, 32, 1, &kind);
            var mapped = connection.Check(XcbWindowNative.MapChecked(connection.Handle, popup.Window));
            if (!mapped.IsSuccess) { return new(mapped.Error); }
            popup.Mapped = true;

            if (placement.GrabsInput && ReferenceEquals(popup.RootPopup, popup) && origin is { } press)
            {
                var grabbed = platform.BeginPopupGrab(popup, press);
                if (!grabbed.IsSuccess) { return new(grabbed.Error); }
            }
            platform.Register(popup);
            if (placement.TracksOpeningPress && origin is { Held: true } opening)
            {
                platform.TrackPopupPress(popup, opening);
            }
            transferred = true;
            return new(popup);
        }
        finally
        {
            if (!transferred) { popup.Dispose(); }
        }
    }

    public Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (placement.GrabsInput != GrabsInput || placement.AcceptsInput != AcceptsInput || _owner.IsDisposed || !_owner.Mapped)
        {
            return new(new PlatformException("The X11 popup owner or presentation has retired."));
        }

        var desktop = Platform.Desktop;
        var connection = desktop.Connection;
        var origin = X11Coordinates.Translate(connection, _owner.Window, connection.Screen.Root, Point.Empty);
        if (!origin.IsSuccess) { return new(origin.Error); }

        float scale = _owner.Configuration.Scale;
        var anchorPoint = new Point(origin.Value.X + LayoutRounding.PhysicalEdge(placement.Anchor.X, scale),
            origin.Value.Y + LayoutRounding.PhysicalEdge(placement.Anchor.Y, scale));
        var bounds = X11PopupPlacement.Place(placement, origin.Value, scale, desktop.DisplayBounds(anchorPoint));
        uint* values = stackalloc uint[4] { unchecked((uint)bounds.X), unchecked((uint)bounds.Y),
            (uint)bounds.Width, (uint)bounds.Height };
        var requested = connection.Check(XcbWindowNative.ConfigureChecked(connection.Handle, Window, 15, values));
        if (!requested.IsSuccess) { return requested; }

        _placement = placement;
        Bounds = bounds;
        var logicalSize = new SizeF(bounds.Width / scale, bounds.Height / scale);
        _pendingPlacement = new((bounds.X - origin.Value.X) / scale, (bounds.Y - origin.Value.Y) / scale,
            logicalSize.Width, logicalSize.Height);
        _placementPending = true;
        Configure(new(logicalSize, bounds.Size, scale, WindowState.Normal, false,
            desktop.SuggestedBounds(anchorPoint, scale).Size));
        return default;
    }

    internal void OwnerMoved()
    {
        if (!IsDisposed && Mapped && !_dismissed)
        {
            var result = Reposition(_placement);
            if (!result.IsSuccess) { Dismiss(result.Error); }
        }
    }

    internal void Dismiss(PlatformException? failure = null)
    {
        if (_dismissed || IsDisposed) { return; }
        _dismissed = true;
        Events.Dismissed(failure);
        Platform.RecordEvent();
    }

    internal override void EmitPending()
    {
        if (_placementPending && !IsDisposed && !_dismissed)
        {
            _placementPending = false;
            Events.Placed(_pendingPlacement);
            Platform.RecordEvent();
        }
        base.EmitPending();
    }

    internal override void NativeEvent(byte kind, nint nativeEvent)
    {
        switch (kind)
        {
            case 12: Exposed(); break;
            case 17: _resources.Destroyed = true; Mapped = false; Dismiss(); break;
            case 18: Mapped = false; Dismiss(); break;
        }
    }

    protected override void DisposeNative()
    {
        Platform.EndPopupGrab(this);
        _resources.Dispose();
    }
}
