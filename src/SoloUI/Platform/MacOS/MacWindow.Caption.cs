using System.Drawing;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacWindow
{
    private const int _captionButtonGap = 8;
    private RectangleF _captionDrag;
    private RectangleF _captionBlank;

    private void ConfigureHostedCaption()
    {
        const int titleHidden = 1;
        Send(NativeWindow, Selector("setTitleVisibility:"), (nint)titleHidden);
        Send(NativeWindow, Selector("setTitlebarAppearsTransparent:"), (byte)1);
        // SoloUI hands blank caption drags to AppKit explicitly.
        Send(NativeWindow, Selector("setMovable:"), (byte)0);
    }

    protected override NativeCaptionLayout NativeCaption
    {
        get
        {
            if (!_hostsCaption || ConfirmedState == WindowState.FullScreen) { return default; }

            var layout = Rect(NativeWindow, Selector("contentLayoutRect"));
            var top = new MacPoint(layout.Origin.X, layout.Origin.Y + layout.Size.Height);
            float height = Math.Max(0, LocalPoint(top).Y);
            var content = Rect(ContentView, Selector("bounds"));
            double left = double.PositiveInfinity;
            double right = double.NegativeInfinity;
            for (int type = 0; type <= 2; type++)
            {
                nint button = Get(NativeWindow, Selector("standardWindowButton:"), (nint)type);
                if (button == 0) { continue; }
                var bounds = Rect(button, Selector("bounds"));
                var start = Point(ContentView, Selector("convertPoint:fromView:"), bounds.Origin, button);
                var end = new MacPoint(bounds.Origin.X + bounds.Size.Width, bounds.Origin.Y);
                var finish = Point(ContentView, Selector("convertPoint:fromView:"), end, button);
                left = Math.Min(left, start.X - content.Origin.X);
                right = Math.Max(right, finish.X - content.Origin.X);
                height = Math.Max(height, (float)(content.Origin.Y + content.Size.Height - start.Y + 4));
            }
            if (left >= right) { return new(default, 0, 0, height, FixedHeight: true, HideIcon: true); }

            bool onLeft = left + right <= content.Size.Width;
            float leading = onLeft ? (float)Math.Max(0, right + _captionButtonGap) : 0;
            float trailing = !onLeft ? (float)Math.Max(0, content.Size.Width - left + _captionButtonGap) : 0;
            return new(default, leading, trailing, height, FixedHeight: true, HideIcon: true);
        }
    }

    public void SetCaptionRegions(in RectangleF reserved, in RectangleF blankContent, in RectangleF systemIcon)
    {
        _captionDrag = reserved;
        _captionBlank = blankContent;
    }

    internal bool TryDragHostedCaption(nint nativeEvent)
    {
        if (!_hostsCaption || ConfirmedState == WindowState.FullScreen || HeldButtons != PointerButtons.None ||
            !Platform.IsActiveShowing(this) ||
            Get(nativeEvent, Selector("clickCount")) != 1)
        {
            return false;
        }

        var point = LocalPoint(Point(nativeEvent, Selector("locationInWindow")));
        double width = Rect(ContentView, Selector("bounds")).Size.Width;
        if (point.X < 4 || point.Y < 4 || point.X >= width - 4) { return false; }
        if (!_captionDrag.Contains(point) && !_captionBlank.Contains(point) && !IsCaptionButtonGap(point, width)) { return false; }

        Send(NativeWindow, Selector("performWindowDragWithEvent:"), nativeEvent);
        return true;
    }

    private bool IsCaptionButtonGap(PointF point, double width)
    {
        if (point.Y < _captionDrag.Top || point.Y >= _captionDrag.Bottom) { return false; }
        var caption = NativeCaption;
        if (caption.Leading > 0)
        {
            return point.X >= caption.Leading - _captionButtonGap && point.X < caption.Leading;
        }
        double endOfCaption = width - caption.Trailing;
        return caption.Trailing > 0 && point.X >= endOfCaption && point.X < endOfCaption + _captionButtonGap;
    }
}
