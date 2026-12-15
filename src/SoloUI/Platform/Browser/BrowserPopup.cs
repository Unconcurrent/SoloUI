using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed class BrowserPopup(BrowserPlatform platform, int id, BrowserSurface owner, ISurfaceEvents events)
    : BrowserSurface(platform, id, owner, events), IPlatformPopup
{
    internal bool GrabsInput { get; private set; }
    private PopupPlacement _placement;
    private PointF _windowOffset;

    public Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        _placement = placement;
        return Reposition();
    }

    internal Result<PlatformException> Reposition()
    {
        var parent = Owner ?? throw new InvalidOperationException("A browser popup needs an owner.");
        GrabsInput = _placement.GrabsInput;
        var offset = parent is BrowserPopup popup ? popup._windowOffset : default;
        var domain = new RectangleF(-offset.X, -offset.Y, Window.ClientSize.Width, Window.ClientSize.Height);
        if (Window.Placement is { } hosted)
        {
            domain = hosted.Group.Viewport;
            domain.Offset(-hosted.Bounds.X - offset.X, -hosted.Bounds.Y - offset.Y);
        }
        var bounds = Fit(_placement, domain);
        _windowOffset = PointF.Add(bounds.Location, new SizeF(offset));
        BrowserInterop.Place(Id, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        Configure(bounds.Size, parent.Scale, _placement.Revision);
        Platform.Enqueue(new(BrowserPlatform.EventKind.Placed, this)
        {
            Bounds = bounds,
            Revision = _placement.Revision,
        });
        return default;
    }

    private static RectangleF Fit(in PopupPlacement placement, RectangleF domain)
    {
        var anchor = placement.Anchor;
        bool horizontal = placement.Side is PopupSide.Left or PopupSide.Right;
        bool before = placement.Side is PopupSide.Left or PopupSide.Above;
        float start = horizontal ? anchor.Left : anchor.Top;
        float end = horizontal ? anchor.Right : anchor.Bottom;
        float mainStart = horizontal ? domain.Left : domain.Top;
        float mainEnd = horizontal ? domain.Right : domain.Bottom;
        float length = horizontal ? placement.Size.Width : placement.Size.Height;
        float breadth = horizontal ? placement.Size.Height : placement.Size.Width;
        float crossStart = horizontal ? domain.Top : domain.Left;
        float crossEnd = horizontal ? domain.Bottom : domain.Right;
        var adjustments = placement.Adjustments;
        bool resize = (adjustments & PopupAdjustments.Resize) != 0;
        if (resize)
        {
            // A retained anchor can lie outside the resized owner. Fit against its nearest visible edge.
            start = Math.Clamp(start, mainStart, mainEnd);
            end = Math.Clamp(end, mainStart, mainEnd);
        }
        float roomBefore = start - mainStart;
        float roomAfter = mainEnd - end;
        if ((adjustments & PopupAdjustments.Flip) != 0 &&
            (before ? roomBefore < length && roomAfter > roomBefore : roomAfter < length && roomBefore > roomAfter))
        {
            before = !before;
        }
        if (resize)
        {
            length = Math.Clamp(before ? roomBefore : roomAfter, Math.Min(1, length), length);
            breadth = Math.Clamp(crossEnd - crossStart, Math.Min(1, breadth), breadth);
        }
        float space = (horizontal ? anchor.Height : anchor.Width) - breadth;
        float cross = (horizontal ? anchor.Top : anchor.Left) +
            (placement.Alignment == PopupAlignment.End ? space : placement.Alignment == PopupAlignment.Center ? space / 2 : 0);
        if ((adjustments & PopupAdjustments.Slide) != 0)
        {
            cross = Math.Clamp(cross, crossStart, Math.Max(crossStart, crossEnd - breadth));
        }
        float main = before ? start - length : end;
        if (resize)
        {
            main = Math.Clamp(main, mainStart, Math.Max(mainStart, mainEnd - length));
        }
        return horizontal ? new(main, cross, length, breadth) : new(cross, main, breadth, length);
    }
}
