using System.Diagnostics.Tracing;
using System.Drawing;

namespace SoloUI;

[EventSource(Name = "SoloUI-ScrollFrame")]
internal sealed class ScrollFrameTrace : EventSource
{
    internal static readonly ScrollFrameTrace Log = new();

    [Event(1)]
    public void TerminalMove(long delta, long movedPixels, long retainedPixels) =>
        WriteEvent(1, delta, movedPixels, retainedPixels);

    [Event(2)]
    public void Raster(long repaintPixels) => WriteEvent(2, repaintPixels);

    [Event(3)]
    public void NativeHandoff(long repairBytes, long changedPixels) => WriteEvent(3, repairBytes, changedPixels);

    [Event(4)]
    public void NativePaint(long boundsPixels) => WriteEvent(4, boundsPixels);

    [Event(5)]
    public void TerminalPresented(long paint, long outputRevision, int viewportTop) =>
        WriteEvent(5, paint, outputRevision, viewportTop);

    internal static long Area(ReadOnlySpan<Rectangle> rectangles)
    {
        long pixels = 0;
        foreach (var rectangle in rectangles) { pixels += (long)rectangle.Width * rectangle.Height; }
        return pixels;
    }
}
