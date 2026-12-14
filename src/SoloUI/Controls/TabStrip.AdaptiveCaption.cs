using System.Drawing;
using System.Globalization;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private readonly record struct HeaderWidths(float Compact, float Minimum, float Readable);

    private readonly record struct HeaderOffer(float Lane, float WidthLimit, bool Uniform, bool Comfortable = true)
    {
        internal float WidthOf(HeaderWidths header) =>
            Uniform ? WidthLimit : Math.Max(Comfortable ? header.Minimum : header.Readable, Math.Min(header.Compact, WidthLimit));
    }

    private static HeaderWidths ExtraHeader(float width) => new(width, width, width);

    private float MeasureIdentifyingFace(string title, bool canClose, Drawing.Icon? icon, float titleWidth,
        float chrome, float natural)
    {
        if (titleWidth <= 0) { return chrome; }
        int prefix = 0;
        for (int grapheme = 0; grapheme < 3 && prefix < title.Length; grapheme++)
        {
            prefix += StringInfo.GetNextTextElementLength(title.AsSpan(prefix));
        }

        float wanted = prefix == title.Length ? titleWidth : Math.Min(titleWidth,
            MeasureText(title[..prefix] + "\u2026", new(float.PositiveInfinity, float.PositiveInfinity)).Width);
        float lower = chrome, upper = natural;
        for (int step = 0; step < 16 && upper - lower > .05f; step++)
        {
            float middle = (lower + upper) / 2;
            var tab = new RectangleF(0, 0, middle, Metrics.TabHeight);
            var close = canClose ? CloseBounds(tab) : RectangleF.Empty;
            if (TabCaptionBounds(tab, close, icon).Width >= wanted) { upper = middle; }
            else { lower = middle; }
        }
        return upper;
    }

    // Fit the actual population. With pressure, a common ceiling reduces long titles evenly before any tab overflows.
    private static HeaderOffer FitCaptionHeaders(SizeF size, float scale, ReadOnlySpan<HeaderWidths> headers,
        float extra, float chooserWidth)
    {
        float natural = extra, minimum = extra, readable = extra, readableTotal = extra;
        float widest = extra, target = extra;
        foreach (var header in headers)
        {
            natural += header.Compact;
            minimum += header.Minimum;
            readableTotal += header.Readable;
            readable = Math.Max(readable, header.Readable);
            target = Math.Max(target, header.Minimum);
            widest = Math.Max(widest, header.Compact);
        }

        float room = size.Width;
        if (natural <= room) { return new(room, float.PositiveInfinity, false); }
        if (readableTotal <= room)
        {
            bool comfortable = minimum <= room;
            return new(room, FitTitleCeiling(headers, room - extra, widest, comfortable), false, comfortable);
        }

        // Preserve at least one whole identifying face beside the chooser when physically possible.
        // The remaining tabs keep the same width in the scrolling strip instead of becoming tiny faces.
        float chooser = Math.Min(room / 2, Math.Min(size.Height, chooserWidth));
        float faceRoom = room - chooser;
        if (faceRoom < readable || faceRoom <= 0) { return new(0, 0, true); }
        int facePixels = Math.Max(1, (int)Math.Floor(Math.Min(faceRoom, target) * scale));
        int availablePixels = Math.Max(0, (int)Math.Floor(faceRoom * scale));
        int wholeFaces = availablePixels / facePixels;
        float lane = LayoutRounding.LogicalEdge(availablePixels, scale);
        // Whole faces partition the full title lane. Rounding must not donate the last fraction of a face to the chooser.
        return new(lane, lane / wholeFaces, true);
    }

    private static float FitTitleCeiling(ReadOnlySpan<HeaderWidths> headers, float room, float widest, bool comfortable)
    {
        float lower = 0, upper = widest;
        for (int step = 0; step < 24 && upper - lower > .01f; step++)
        {
            float middle = (lower + upper) / 2;
            float occupied = 0;
            foreach (var header in headers)
            {
                occupied += Math.Max(comfortable ? header.Minimum : header.Readable, Math.Min(header.Compact, middle));
            }
            if (occupied <= room) { lower = middle; }
            else { upper = middle; }
        }
        return lower;
    }
}
