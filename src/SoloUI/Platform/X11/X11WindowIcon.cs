using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Drawing;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal static unsafe class X11WindowIcon
{
    internal static void Set(X11Connection connection, uint window, uint property, Icon? icon)
    {
        if (icon is null)
        {
            _ = XcbWindowNative.DeleteProperty(connection.Handle, window, property);
            return;
        }

        ReadOnlySpan<int> sizes = [16, 32, 48, 64, 128];
        long limit = XcbNative.MaximumRequestLength(connection.Handle) - 6L;
        int words = 0;
        int count = 0;
        foreach (int edge in sizes)
        {
            int next = words + 2 + edge * edge;
            if (next > limit) { break; }
            words = next;
            count++;
        }
        if (count == 0) { return; }

        var payload = new uint[words];
        int offset = 0;
        foreach (int edge in sizes[..count])
        {
            payload[offset] = payload[offset + 1] = (uint)edge;
            CopyIcon(icon, edge, payload.AsSpan(offset + 2, edge * edge));
            offset += 2 + edge * edge;
        }

        fixed (uint* data = payload)
        {
            const uint cardinal = 6;
            _ = XcbWindowNative.SetProperty(connection.Handle, 0, window, property, cardinal, 32, (uint)words, data);
        }
    }

    private static void CopyIcon(Icon icon, int edge, Span<uint> destination)
    {
        using var bitmap = new Bitmap(edge, edge);
        var canvas = new Canvas(bitmap);
        Rectangle[] damage = [new(0, 0, edge, edge)];
        canvas.BeginPaint(Point.Empty, 1, damage);
        try { canvas.DrawIconArtwork(icon, 0, 0, edge, edge, edge / 24f, Color.Black); }
        finally { canvas.AbortPaint(); }

        var pixels = bitmap.Pixels;
        for (int index = 0, pixel = 0; index < destination.Length; index++, pixel += 4)
        {
            uint alpha = pixels[pixel + 3];
            destination[index] = alpha == 0 ? 0
                : (alpha << 24) | (Straight(pixels[pixel + 2], alpha) << 16)
                | (Straight(pixels[pixel + 1], alpha) << 8) | Straight(pixels[pixel], alpha);
        }
    }

    private static uint Straight(uint component, uint alpha) => (component * 255 + alpha / 2) / alpha;
}
