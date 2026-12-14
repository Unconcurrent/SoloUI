using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed unsafe class WindowsCursor : IDisposable
{
    private Cursor _request = Cursor.Arrow;
    private float _scale;
    private nint _handle;
    private bool _owned;

    internal void Set(Cursor cursor, float scale, bool apply = false)
    {
        if (_request == cursor && _scale == scale)
        {
            if (apply) { Apply(); }
            return;
        }

        Cursor? image = cursor.Kind == SystemCursor.Custom ? cursor : null;
        nint next = 0;
        if (image is null)
        {
            int id = Id(cursor.Kind);
            if (id != 0) { next = Win32.LoadCursor(0, id); }
            if (next == 0) { image = CursorArtwork.Get(cursor.Kind); }
        }
        if (image is not null) { next = Create(image, scale); }
        bool custom = image is not null;
        if (next == 0 && _request == cursor && _owned)
        {
            // The previous realization of this custom request is still usable.
            if (apply) { Apply(); }
            return;
        }

        nint previous = _owned ? _handle : 0;
        bool wasCurrent = IsCurrent(previous);
        if (apply || wasCurrent) { Apply(next); }
        if (wasCurrent && IsCurrent(previous))
        {
            // Windows kept the previous cursor. Keep its ownership and retry on the next request.
            if (custom && next != 0) { _ = Win32.DestroyCursor(next); }
            return;
        }

        _request = cursor;
        _scale = scale;
        _handle = next;
        _owned = custom && next != 0;
        if (previous != 0) { _ = Win32.DestroyCursor(previous); }
    }

    internal void Rescale(float scale)
    {
        if (_owned && _scale != scale)
        {
            Set(_request, scale);
        }
    }

    internal void Apply() => Apply(_handle);

    private static bool IsCurrent(nint handle) => handle != 0 && Win32.GetCursor() == handle;

    private static void Apply(nint handle) => _ = Win32.SetCursor(handle != 0 ? handle : Win32.LoadCursor(0, 32512));

    private static int Id(SystemCursor kind) => kind switch
    {
        SystemCursor.Arrow => 32512,
        SystemCursor.IBeam => 32513,
        SystemCursor.Wait => 32514,
        SystemCursor.Crosshair => 32515,
        SystemCursor.ResizeTopLeftBottomRight => 32642,
        SystemCursor.ResizeTopRightBottomLeft => 32643,
        SystemCursor.ResizeHorizontal => 32644,
        SystemCursor.ResizeVertical => 32645,
        SystemCursor.Move => 32646,
        SystemCursor.NotAllowed => 32648,
        SystemCursor.Hand => 32649,
        SystemCursor.Progress => 32650,
        SystemCursor.Help => 32651,
        _ => 0,
    };

    private static nint Create(Cursor cursor, float scale)
    {
        var width = Math.Clamp(WindowsSurface.Pixel(cursor.Size.Width, scale), 1, 1024);
        var height = Math.Clamp(WindowsSurface.Pixel(cursor.Size.Height, scale), 1, 1024);
        var info = new Win32.BitmapInfo
        {
            Size = (uint)sizeof(Win32.BitmapInfo),
            Width = width,
            Height = -height,
            Planes = 1,
            BitsPerPixel = 32,
        };
        var color = Win32.CreateDIBSection(0, in info, 0, out var pixels, 0, 0);
        if (color == 0)
        {
            return 0;
        }

        var maskBytes = new byte[((width + 15) / 16) * 2 * height];
        nint mask;
        fixed (byte* data = maskBytes)
        {
            mask = Win32.CreateBitmap(width, height, 1, 1, data);
        }

        try
        {
            if (mask == 0)
            {
                return 0;
            }

            var output = new Span<int>((void*)pixels, width * height);
            var source = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(cursor.Pixels);
            for (var y = 0; y < height; y++)
            {
                var row = y * cursor.PixelHeight / height * cursor.PixelWidth;
                for (var x = 0; x < width; x++)
                {
                    output[y * width + x] = source[row + x * cursor.PixelWidth / width];
                }
            }

            var icon = new Win32.IconInfo
            {
                HotX = (uint)Math.Clamp(WindowsSurface.Pixel(cursor.HotSpot.X, scale), 0, width - 1),
                HotY = (uint)Math.Clamp(WindowsSurface.Pixel(cursor.HotSpot.Y, scale), 0, height - 1),
                Color = color,
                Mask = mask,
            };

            return Win32.CreateIconIndirect(in icon);
        }
        finally
        {
            _ = Win32.DeleteObject(mask);
            _ = Win32.DeleteObject(color);
        }
    }

    public void Dispose()
    {
        if (_owned)
        {
            if (IsCurrent(_handle))
            {
                Apply(0);
                if (IsCurrent(_handle)) { return; }
            }
            _ = Win32.DestroyCursor(_handle);
        }

        _handle = 0;
        _owned = false;
    }
}
