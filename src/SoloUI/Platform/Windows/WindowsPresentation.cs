using System.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Platform.Windows;

// One top-down DIB retains the last submitted image across native exposures.
internal sealed unsafe class WindowsPresentation : IDisposable
{
    private nint _dc;
    private nint _bitmap;
    private nint _original;
    private nint _pixels;
    private Size _size;
    private int _generation = -1;
    private bool _observeSubmissionPaint;
    internal bool CompletedSubmissionPaint { get; private set; }

    internal bool Present(nint window, PresentationTracker tracker, ReadOnlySpan<byte> pixels, Rectangle transparentCaption)
    {
        CompletedSubmissionPaint = false;
        var size = tracker.PixelSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return true;
        }

        if (_size != size || _generation != tracker.Generation)
        {
            Dispose();
            if (!Allocate(size))
            {
                return false;
            }

            _generation = tracker.Generation;
        }

        // GDI may batch a previous BitBlt that reads this DIB. Finish it before CPU writes.
        _ = Win32.GdiFlush();
        foreach (var damage in tracker.PendingDamage(0))
        {
            CopyPixels(pixels, damage, transparentCaption);
        }

        foreach (var damage in tracker.ChangedSinceLastPresent)
        {
            var rectangle = new Win32.Rect { Left = damage.Left, Top = damage.Top, Right = damage.Right, Bottom = damage.Bottom };
            _ = Win32.InvalidateRect(window, &rectangle, 0);
        }

        if (ScrollFrameTrace.Log.IsEnabled())
        {
            ScrollFrameTrace.Log.NativeHandoff(4 * ScrollFrameTrace.Area(tracker.PendingDamage(0)),
                ScrollFrameTrace.Area(tracker.ChangedSinceLastPresent));
        }
        _observeSubmissionPaint = TerminalCyclesTrace.Log.IsEnabled() && !tracker.ChangedSinceLastPresent.IsEmpty;
        tracker.MarkPresented(0);
        if (Win32.UpdateWindow(window) == 0) { CompletedSubmissionPaint = false; }
        _observeSubmissionPaint = false;
        return true;
    }

    internal void Paint(nint window)
    {
        var dc = Win32.BeginPaint(window, out var paint);
        if (dc == 0)
        {
            return;
        }

        bool copied = false;
        try
        {
            copied = Blit(dc, paint.Bounds);
            if (ScrollFrameTrace.Log.IsEnabled())
            {
                var bounds = paint.Bounds;
                ScrollFrameTrace.Log.NativePaint((long)bounds.Width * bounds.Height);
            }
        }
        finally
        {
            bool ended = Win32.EndPaint(window, in paint) != 0;
            if (_observeSubmissionPaint && copied && ended) { CompletedSubmissionPaint = true; }
        }
    }

    internal void PrintClient(nint window, nint dc, Bitmap? composed, Rectangle transparentCaption)
    {
        if (dc == 0 || Win32.GetClientRect(window, out var client) == 0) { return; }
        if (composed is not null)
        {
            // The native client snapshot borrows the retained raster on demand. DirectComposition keeps no GDI copy.
            var size = new Size(composed.Width, composed.Height);
            if (_size != size)
            {
                Dispose();
                if (!Allocate(size)) { return; }
            }
            _ = Win32.GdiFlush();
            CopyPixels(composed.Pixels, new Rectangle(Point.Empty, size), transparentCaption);
        }
        _ = Blit(dc, client);
    }

    private void CopyPixels(ReadOnlySpan<byte> pixels, Rectangle damage, Rectangle transparentCaption)
    {
        int stride = _size.Width * 4;
        int length = damage.Width * 4;
        int offset = damage.Top * stride + damage.Left * 4;
        for (int row = 0; row < damage.Height; row++, offset += stride)
        {
            pixels.Slice(offset, length).CopyTo(new Span<byte>((byte*)_pixels + offset, length));
        }

        // The DWM supplies the native caption over the clear part of the client bitmap.
        var glass = Rectangle.Intersect(transparentCaption, damage);
        for (int row = glass.Top; row < glass.Bottom; row++)
        {
            new Span<byte>((byte*)_pixels + row * stride + glass.Left * 4, glass.Width * 4).Clear();
        }
    }

    private bool Blit(nint dc, Win32.Rect bounds)
    {
        var right = Math.Min(bounds.Right, _size.Width);
        var bottom = Math.Min(bounds.Bottom, _size.Height);
        if (right < bounds.Right)
        {
            var left = Math.Max(bounds.Left, right);
            _ = Win32.PatBlt(dc, left, bounds.Top, bounds.Right - left, bounds.Height, 0x42);
        }

        if (bottom < bounds.Bottom && right > bounds.Left)
        {
            var top = Math.Max(bounds.Top, bottom);
            _ = Win32.PatBlt(dc, bounds.Left, top, right - bounds.Left, bounds.Bottom - top, 0x42);
        }

        if (_dc != 0 && right > bounds.Left && bottom > bounds.Top)
        {
            return Win32.BitBlt(dc, bounds.Left, bounds.Top, right - bounds.Left, bottom - bounds.Top,
                _dc, bounds.Left, bounds.Top, 0x00cc0020) != 0;
        }
        return false;
    }

    private bool Allocate(Size size)
    {
        _dc = Win32.CreateCompatibleDC(0);
        if (_dc != 0)
        {
            var info = new Win32.BitmapInfo
            {
                Size = (uint)sizeof(Win32.BitmapInfo),
                Width = size.Width,
                Height = -size.Height,
                Planes = 1,
                BitsPerPixel = 32,
            };
            _bitmap = Win32.CreateDIBSection(_dc, in info, 0, out _pixels, 0, 0);
            if (_bitmap != 0)
            {
                _original = Win32.SelectObject(_dc, _bitmap);
            }
        }

        if (_original == 0 || _original == -1)
        {
            Dispose();
            return false;
        }

        _size = size;
        return true;
    }

    public void Dispose()
    {
        if (_original != 0 && _original != -1)
        {
            _ = Win32.SelectObject(_dc, _original);
        }

        if (_bitmap != 0)
        {
            _ = Win32.DeleteObject(_bitmap);
        }

        if (_dc != 0)
        {
            _ = Win32.DeleteDC(_dc);
        }

        _original = 0;
        _bitmap = 0;
        _dc = 0;
        _pixels = 0;
        _size = default;
        _generation = -1;
    }
}
