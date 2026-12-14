using System.Drawing;
using SoloUI.Platform;
using SoloUI.Text;

namespace SoloUI.Visuals;

public partial class Text
{
    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease DescriptionLayout()
    {
        var owner = Owner;
        var renderer = owner?.Surface?.TextRenderer;
        ObjectDisposedException.ThrowIf(owner is null || renderer is null, this);
        var font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        return PrepareLayout(renderer, font, LayoutOptions(renderer, font, _bounds.Width - _trailingWidth, Trimming));
    }

    internal int DescriptionLine(int index, TextAffinity affinity)
    {
        using var prepared = DescriptionLayout();
        return prepared.Value.Geometry.CaretLine(index, affinity);
    }

    internal TextInputRange? DescriptionLineRange(int index)
    {
        using var prepared = DescriptionLayout();
        var lines = prepared.Value.Lines;
        if ((uint)index >= (uint)lines.Length) { return null; }
        var line = lines[index];
        return new(line.Start, line.ConsumedLength);
    }

    private RectangleF Viewport()
    {
        if (Owner is not { Surface: { } surface } owner) { return default; }
        var clip = WindowFrame.ClipOf(owner);
        float scale = surface.Scale;
        var bounds = _bounds;
        bounds.Offset(owner.WindowOrigin);
        return RectangleF.Intersect(bounds, new(clip.Left / scale, clip.Top / scale, clip.Width / scale, clip.Height / scale));
    }

    private PointF WindowPlacement(TextLayoutBuffer layout)
    {
        var origin = Placement(layout);
        var at = Owner?.WindowOrigin ?? default;
        return new(at.X + (float)origin.X, at.Y + (float)origin.Y);
    }

    internal TextInputRange? DescriptionVisibleRange()
    {
        var clip = Viewport();
        if (clip.IsEmpty) { return null; }
        using var prepared = DescriptionLayout();
        var layout = prepared.Value;
        var origin = WindowPlacement(layout);
        clip.Offset(-origin.X, -origin.Y);
        var geometry = layout.Geometry;
        int start = -1, end = 0;
        for (int i = geometry.LineAtHeight(clip.Top); i < layout.Lines.Length; i++)
        {
            var line = layout.Lines[i];
            if (line.Y >= clip.Bottom) { break; }
            if (line.Y + line.Height <= clip.Top || geometry.VisibleSlice(i, clip.Left, clip.Right) is not { } slice) { continue; }
            if (start < 0) { start = slice.Start; }
            end = slice.End;
        }
        return start < 0 ? null : new(start, end - start);
    }

    internal RectangleF DescriptionBounds(TextInputRange range, TextAffinity affinity)
    {
        var clip = Viewport();
        if (clip.IsEmpty) { return default; }
        using var prepared = DescriptionLayout();
        var layout = prepared.Value;
        var geometry = layout.Geometry;
        var origin = WindowPlacement(layout);
        if (range.Length == 0)
        {
            var line = layout.Lines[geometry.CaretLine(range.Start, affinity)];
            if (line.IsTrimmed && range.Start > line.Start + line.VisibleLength) { return default; }
            var caret = geometry.GetCaretBounds(range.Start, affinity);
            caret.Offset(origin);
            return ClipText(caret, clip);
        }
        int first = Math.Max(geometry.FirstSelectedLine(range.Start), geometry.LineAtHeight(clip.Top - origin.Y));
        var result = RectangleF.Empty;
        for (int i = first; i < layout.Lines.Length; i++)
        {
            var line = layout.Lines[i];
            if (line.Start >= range.End || line.Y + origin.Y >= clip.Bottom) { break; }
            if (line.IsTrimmed && range.Start >= line.Start + line.VisibleLength) { continue; }
            var bounds = geometry.SelectionRectangle(i, range.Start, range.End, includeEllipsis: false);
            bounds.Offset(origin);
            bounds = ClipText(bounds, clip);
            if (bounds.Height > 0) { result = result.Height == 0 ? bounds : RectangleF.Union(result, bounds); }
        }
        return result;
    }

    private static RectangleF ClipText(RectangleF bounds, RectangleF clip)
    {
        if (bounds.Width > 0) { return RectangleF.Intersect(bounds, clip); }
        float top = Math.Max(bounds.Top, clip.Top);
        float bottom = Math.Min(bounds.Bottom, clip.Bottom);
        return bounds.X >= clip.Left && bounds.X <= clip.Right && bottom > top ? new(bounds.X, top, 0, bottom - top) : default;
    }

    internal bool TryDescriptionHit(PointF point, out int index)
    {
        index = 0;
        if (!Viewport().Contains(point)) { return false; }
        using var prepared = DescriptionLayout();
        var layout = prepared.Value;
        var origin = WindowPlacement(layout);
        point = new(point.X - origin.X, point.Y - origin.Y);
        if (!layout.Geometry.TryGetInputIndex(point, out index)) { return false; }
        var line = layout.Lines[layout.Geometry.LineAtHeight(point.Y)];
        return index < line.Start + line.VisibleLength;
    }
}
