using System.Runtime.InteropServices;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsToolboxFeedback : IDisposable
{
    private const uint _toolWindow = 0x00000080 | 0x08000000;
    private const uint _layeredImage = 0x00080000 | 0x00000020 | 0x00000008;
    private readonly ToolboxDrag _receipt;
    private readonly WindowsCursor _cursor = new();
    private readonly Win32.Point _size;
    private Win32.Point _lastPosition;
    private nint _window;
    private nint _dc;
    private nint _bitmap;
    private nint _formerBitmap;
    private bool _shown;

    internal WindowsToolboxFeedback(WindowsSurface origin, ToolboxDrag receipt, ToolboxDragVisual visual)
    {
        _receipt = receipt;
        var image = visual.Image;
        _size = new Win32.Point { X = image.Width, Y = image.Height };
        _window = Win32.CreateWindow(_toolWindow | _layeredImage, "STATIC", string.Empty,
            0x80000000 | 0x08000000, 0, 0, image.Width, image.Height, origin.Handle, 0, 0, 0);
        if (_window == 0) { return; }

        _dc = Win32.CreateCompatibleDC(0);
        if (_dc == 0) { return; }
        var info = new Win32.BitmapInfo
        {
            Size = (uint)sizeof(Win32.BitmapInfo),
            Width = image.Width,
            Height = -image.Height,
            Planes = 1,
            BitsPerPixel = 32,
        };
        _bitmap = Win32.CreateDIBSection(_dc, in info, 0, out var pixels, 0, 0);
        if (_bitmap == 0 || pixels == 0) { return; }
        image.Pixels.CopyTo(new Span<byte>((void*)pixels, image.Pixels.Length));
        _formerBitmap = Win32.SelectObject(_dc, _bitmap);
        if (_formerBitmap == 0 || _formerBitmap == -1) { return; }

        Hotspot = new Win32.Point { X = visual.Hotspot.X, Y = visual.Hotspot.Y };
        IsReady = PaintPosition();
    }

    internal bool IsReady { get; }
    private Win32.Point Hotspot { get; }
    internal bool Retired => !_receipt.IsLive;

    internal bool PaintPosition()
    {
        if (_receipt.ShowsProjection)
        {
            if (_shown) { _ = Win32.ShowWindow(_window, 0); }
            _shown = false;
            return true;
        }

        if (GetCursorPos(out var point) == 0) { return false; }
        point.X -= Hotspot.X;
        point.Y -= Hotspot.Y;
        if (_shown && point.X == _lastPosition.X && point.Y == _lastPosition.Y) { return true; }
        var source = default(Win32.Point);
        var blend = new Blend { Opacity = 255, PerPixelAlpha = 1 };
        if (UpdateLayeredWindow(_window, 0, in point, in _size, _dc, in source, 0, in blend, 2) == 0) { return false; }
        if (!_shown) { _ = Win32.ShowWindow(_window, 4); }
        _shown = true;
        _lastPosition = point;
        return true;
    }

    internal void ShowHand(float scale) => _cursor.Set(Cursor.Grabbing, scale, apply: true);

    public void Dispose()
    {
        if (_window != 0) { _ = Win32.DestroyWindow(_window); _window = 0; }
        if (_formerBitmap != 0 && _formerBitmap != -1) { _ = Win32.SelectObject(_dc, _formerBitmap); }
        if (_bitmap != 0) { _ = Win32.DeleteObject(_bitmap); _bitmap = 0; }
        if (_dc != 0) { _ = Win32.DeleteDC(_dc); _dc = 0; }
        _cursor.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend
    {
        internal byte Operation;
        internal byte Flags;
        internal byte Opacity;
        internal byte PerPixelAlpha;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Win32.Point point);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int UpdateLayeredWindow(nint window, nint screen, in Win32.Point position, in Win32.Point size,
        nint source, in Win32.Point origin, uint colorKey, in Blend blend, uint flags);
}
