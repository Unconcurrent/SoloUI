using System.Drawing;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacWindow
{
    private bool _trackDesktopPlacement;

    protected override DesktopWindowPosition? DesktopPosition
    {
        get
        {
            if (!_trackDesktopPlacement || ConfirmedState != WindowState.Normal) { return null; }
            var frame = Rect(NativeWindow, Selector("frame"));
            return new(DesktopCoordinates.AppKit, new((float)frame.Origin.X, (float)frame.Origin.Y));
        }
    }

    private void ApplyStartupPlacement(DesktopWindowPlacement? placement)
    {
        if (placement?.Position is { Coordinates: DesktopCoordinates.AppKit } saved)
        {
            Send(NativeWindow, Selector("setFrameOrigin:"), new MacPoint(saved.Origin.X, saved.Origin.Y));
        }
        else { Send(NativeWindow, Selector("center")); }

        if (placement is null) { return; }
        var screen = Get(NativeWindow, Selector("screen"));
        if (screen == 0) { screen = Get(Class("NSScreen"), Selector("mainScreen")); }
        if (screen == 0) { return; }

        var work = ScreenWorkArea(screen);
        var frame = PlacementRectangle(Rect(NativeWindow, Selector("frame")));
        SetPlacementFrame(DesktopWindowPlacement.Fit(work, frame.Location, frame.Size));
    }

    internal void RecoverDisplayPlacement(ReadOnlySpan<RectangleF> workAreas)
    {
        if (!_hostsCaption || !IsShown || _fullScreenTransition is not null || ConfirmedState != WindowState.Normal) { return; }
        var frame = PlacementRectangle(Rect(NativeWindow, Selector("frame")));
        if (RecoveredCaptionFrame(frame, NativeCaption.Height, workAreas) is { } recovered) { SetPlacementFrame(recovered); }
    }

    internal static RectangleF? RecoveredCaptionFrame(RectangleF frame, float captionHeight, ReadOnlySpan<RectangleF> workAreas)
    {
        if (!(frame.Width > 0 && frame.Height > 0 && captionHeight > 0)) { return null; }
        captionHeight = Math.Min(captionHeight, frame.Height);
        var caption = new RectangleF(frame.X, frame.Bottom - captionHeight, frame.Width, captionHeight);
        float reachableWidth = Math.Min(32, caption.Width);
        float reachableHeight = Math.Min(16, caption.Height);
        RectangleF? nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (var work in workAreas)
        {
            if (work.Width <= 0 || work.Height <= 0) { continue; }
            var visible = RectangleF.Intersect(work, caption);
            if (visible.Width >= reachableWidth && visible.Height >= reachableHeight) { return null; }

            var fitted = DesktopWindowPlacement.Fit(work, frame.Location, frame.Size);
            float dx = fitted.X - frame.X;
            float dy = fitted.Y - frame.Y;
            float distance = dx * dx + dy * dy;
            if (distance >= nearestDistance) { continue; }
            nearest = fitted;
            nearestDistance = distance;
        }
        return nearest;
    }

    internal static RectangleF ScreenWorkArea(nint screen) => PlacementRectangle(Rect(screen, Selector("visibleFrame")));

    private static RectangleF PlacementRectangle(MacRect frame) =>
        new((float)frame.Origin.X, (float)frame.Origin.Y, (float)frame.Size.Width, (float)frame.Size.Height);

    private void SetPlacementFrame(RectangleF frame) =>
        Send(NativeWindow, Selector("setFrame:display:"), new MacRect(frame.X, frame.Y, frame.Width, frame.Height), (byte)0);
}
