using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SoloUI.Drawing;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed class X11ToolboxCursors(X11Platform platform) : IDisposable
{
    private uint _refused;
    private uint _copy;
    private uint _projected;

    internal uint Select(bool accepts, bool projected) =>
        !accepts ? _refused : projected && _projected != 0 ? _projected : _copy;

    internal Result<PlatformException> Initialize(ToolboxDragVisual? visual, float scale)
    {
        int badge = Math.Max(9, LayoutRounding.PhysicalEdge(13, scale));
        var refused = Create(visual, badge, copy: false);
        if (!refused.IsSuccess) { return new(refused.Error); }
        _refused = refused.Value;
        var copy = Create(visual, badge, copy: true);
        if (!copy.IsSuccess) { return new(copy.Error); }
        _copy = copy.Value;
        if (visual is null) { return default; }
        var projected = Create(null, badge, copy: true);
        if (!projected.IsSuccess) { return new(projected.Error); }
        _projected = projected.Value;
        return default;
    }

    private Result<uint, PlatformException> Create(ToolboxDragVisual? visual, int badge, bool copy)
    {
        var hot = visual?.Hotspot ?? Point.Empty;
        var specimen = visual?.Image;
        int badgeX = hot.X - badge / 2;
        int badgeY = Math.Max(hot.Y - badge / 2, specimen?.Height ?? 0);
        int left = Math.Min(0, badgeX), top = Math.Min(0, hot.Y);
        int width = Math.Max(specimen?.Width ?? 0, badgeX + badge) - left;
        int height = Math.Max(badgeY + badge, hot.Y + 1) - top;
        if (width > short.MaxValue || height > short.MaxValue || (long)width * height * 4 > Array.MaxLength)
        {
            return new(new PlatformException("The rendered Toolbox cursor exceeds the X11 image limits."));
        }

        using var image = new Bitmap(width, height);
        if (specimen is not null)
        {
            for (int row = 0; row < specimen.Height; row++)
            {
                specimen.Pixels.Slice(row * specimen.Stride, specimen.Stride)
                    .CopyTo(image.WritablePixels.Slice((row - top) * image.Stride - left * 4, specimen.Stride));
            }
        }
        DrawBadge(image, badgeX - left, badgeY - top, badge, copy);
        return platform.Cursors.CreateDragImage(image, new(hot.X - left, hot.Y - top));
    }

    private static void DrawBadge(Bitmap image, int x, int y, int size, bool copy)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(image.WritablePixels);
        int center = size / 2;
        int radius = center * center;
        int stroke = Math.Max(1, size / 10);
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                int dx = column - center, dy = row - center;
                int distance = dx * dx + dy * dy;
                if (distance > radius) { continue; }
                bool mark = copy ? Math.Abs(dx) <= stroke || Math.Abs(dy) <= stroke : Math.Abs(dx + dy) <= stroke;
                pixels[(y + row) * image.Width + x + column] = distance <= (center - 1) * (center - 1) && mark
                    ? 0xffffffffu : copy ? 0xff166936u : 0xffa22626u;
            }
        }
    }

    public void Dispose()
    {
        Free(ref _refused);
        Free(ref _copy);
        Free(ref _projected);
    }

    private void Free(ref uint cursor)
    {
        if (cursor == 0) { return; }
        _ = XcbCursorNative.FreeCursor(platform.Desktop.Connection.Handle, cursor);
        cursor = 0;
    }
}
