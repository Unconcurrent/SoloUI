using System.Runtime.InteropServices;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsIcon
{
    internal static nint CreateSmall(Icon icon) => Create(icon, Math.Clamp(Win32.GetSystemMetrics(49), 16, 256));

    internal static nint Create(Icon icon, int width)
    {
        using var image = icon.Render(width);
        var description = new Win32.BitmapInfo
        {
            Size = (uint)sizeof(Win32.BitmapInfo),
            Width = width,
            Height = -width,
            Planes = 1,
            BitsPerPixel = 32,
        };
        nint color = Win32.CreateDIBSection(0, in description, 0, out var pixels, 0, 0);
        if (color == 0) { return 0; }
        nint mask = 0;
        try
        {
            image.Pixels.CopyTo(new Span<byte>((void*)pixels, width * width * 4));
            Span<byte> emptyMask = stackalloc byte[((width + 15) / 16) * 2 * width];
            emptyMask.Clear();
            fixed (byte* bytes = emptyMask) { mask = Win32.CreateBitmap(width, width, 1, 1, bytes); }
            return mask != 0 ? Win32.CreateIconIndirect(new Win32.IconInfo { IsIcon = 1, Color = color, Mask = mask }) : 0;
        }
        finally
        {
            if (mask != 0) { _ = Win32.DeleteObject(mask); }
            _ = Win32.DeleteObject(color);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "DestroyIcon")]
    internal static partial int Destroy(nint icon);
}
