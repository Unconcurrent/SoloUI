using System.Buffers;
using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

// A premultiplied client visual leaves pointer routing and nonclient controls on the ordinary HWND.
internal sealed unsafe partial class WindowsBackdropPresentation : IDisposable
{
    internal const uint NoRedirectionBitmap = 0x00200000;
    private static readonly Guid _dxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid _dxgiSurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
    private static readonly Guid _texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid _compositionDevice = new("c37ea93a-e7aa-450d-b16f-9746cb0407f3");

    private nint _context, _device, _target, _visual, _surface;
    private Size _size;
    private int _generation = -1;

    internal static WindowsBackdropPresentation? TryCreate(nint window)
    {
        var result = new WindowsBackdropPresentation();
        if (result.Initialize(window)) { return result; }
        result.Dispose();
        return null;
    }

    internal bool IsDeviceValid()
    {
        var check = (delegate* unmanaged[Stdcall]<nint, int*, int>)WindowsCom.Method(_device, 26);
        int valid = 0;
        return check(_device, &valid) >= 0 && valid != 0;
    }

    private bool Initialize(nint window)
    {
        // D3D_DRIVER_TYPE_HARDWARE, then WARP on a desktop without an available graphics adapter.
        const uint bgraSupport = 0x20;
        int created = CreateD3DDevice(0, 1, 0, bgraSupport, 0, 0, 7, out nint d3d, 0, out _context);
        if (created < 0) { created = CreateD3DDevice(0, 5, 0, bgraSupport, 0, 0, 7, out d3d, 0, out _context); }
        if (created < 0) { return false; }
        nint dxgi = 0;
        try
        {
            if (WindowsCom.Query(d3d, _dxgiDevice, out dxgi) < 0 ||
                DCompositionCreateDevice(dxgi, in _compositionDevice, out _device) < 0) { return false; }
            var createTarget = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)WindowsCom.Method(_device, 6);
            var createVisual = (delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(_device, 7);
            nint target = 0, visual = 0;
            if (createTarget(_device, window, 0, &target) < 0) { return false; }
            _target = target;
            if (createVisual(_device, &visual) < 0) { return false; }
            _visual = visual;
            return ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(_target, 3))(_target, _visual) >= 0;
        }
        finally
        {
            WindowsCom.Release(dxgi);
            WindowsCom.Release(d3d);
        }
    }

    internal bool Present(PresentationTracker tracker, ReadOnlySpan<byte> pixels, Rectangle caption)
    {
        var size = tracker.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) { return true; }
        var area = new Rectangle(Point.Empty, size);
        if (size != _size || tracker.Generation != _generation)
        {
            if (!SetSurface(size)) { return false; }
            _size = size;
            _generation = tracker.Generation;
        }
        else
        {
            area = Rectangle.Empty;
            foreach (var damage in tracker.PendingDamage(0))
            {
                area = area.IsEmpty ? damage : Rectangle.Union(area, damage);
            }
            if (area.IsEmpty) { return true; }
        }
        if (!Upload(area, pixels, size.Width * 4, caption) ||
            ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(_device, 3))(_device) < 0) { return false; }
        tracker.MarkPresented(0);
        return true;
    }

    private bool SetSurface(Size size)
    {
        var create = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, nint*, int>)WindowsCom.Method(_device, 8);
        nint surface = 0;
        const uint bgra = 87, premultiplied = 1;
        if (create(_device, (uint)size.Width, (uint)size.Height, bgra, premultiplied, &surface) < 0) { return false; }
        var setContent = (delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(_visual, 15);
        if (setContent(_visual, surface) < 0)
        {
            WindowsCom.Release(surface);
            return false;
        }
        WindowsCom.Release(_surface);
        _surface = surface;
        return true;
    }

    private bool Upload(Rectangle area, ReadOnlySpan<byte> pixels, int stride, Rectangle caption)
    {
        var draw = (delegate* unmanaged[Stdcall]<nint, Win32.Rect*, Guid*, nint*, Win32.Point*, int>)WindowsCom.Method(_surface, 3);
        var destination = new Win32.Rect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
        var iid = _dxgiSurface;
        nint buffer = 0;
        Win32.Point offset = default;
        if (draw(_surface, &destination, &iid, &buffer, &offset) < 0) { return false; }
        nint texture = 0;
        int ended;
        try
        {
            if (WindowsCom.Query(buffer, _texture2D, out texture) < 0) { return false; }
            var box = new TextureBox
            {
                Left = (uint)offset.X,
                Top = (uint)offset.Y,
                Right = (uint)(offset.X + area.Width),
                Bottom = (uint)(offset.Y + area.Height),
                Back = 1,
            };
            CopyTexture(texture, in box, pixels, stride, area, Rectangle.Intersect(caption, area));
        }
        finally
        {
            WindowsCom.Release(texture);
            WindowsCom.Release(buffer);
            ended = ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(_surface, 4))(_surface);
        }
        return ended >= 0;
    }

    private void CopyTexture(nint texture, in TextureBox box, ReadOnlySpan<byte> pixels, int stride, Rectangle area, Rectangle glass)
    {
        var update = (delegate* unmanaged[Stdcall]<nint, nint, uint, TextureBox*, byte*, uint, uint, void>)
            WindowsCom.Method(_context, 48);
        int source = area.Top * stride + area.Left * 4;
        fixed (TextureBox* target = &box)
        {
            if (glass.IsEmpty)
            {
                fixed (byte* data = pixels) { update(_context, texture, 0, target, data + source, (uint)stride, 0); }
                return;
            }

            int width = area.Width * 4;
            byte[] scratch = ArrayPool<byte>.Shared.Rent(checked(width * area.Height));
            try
            {
                for (int y = 0; y < area.Height; y++)
                {
                    pixels.Slice(source + y * stride, width).CopyTo(scratch.AsSpan(y * width, width));
                }
                for (int y = glass.Top; y < glass.Bottom; y++)
                {
                    scratch.AsSpan((y - area.Top) * width + (glass.Left - area.Left) * 4, glass.Width * 4).Clear();
                }
                fixed (byte* data = scratch) { update(_context, texture, 0, target, data, (uint)width, 0); }
            }
            finally { ArrayPool<byte>.Shared.Return(scratch); }
        }
    }

    public void Dispose()
    {
        WindowsCom.Release(_surface);
        WindowsCom.Release(_visual);
        WindowsCom.Release(_target);
        WindowsCom.Release(_device);
        WindowsCom.Release(_context);
        _surface = _visual = _target = _device = _context = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureBox
    {
        internal uint Left, Top, Front, Right, Bottom, Back;
    }

    [LibraryImport("d3d11.dll", EntryPoint = "D3D11CreateDevice")]
    private static partial int CreateD3DDevice(nint adapter, uint driverType, nint software, uint flags,
        nint featureLevels, uint levelCount, uint sdk, out nint device, nint actualLevel, out nint context);

    [LibraryImport("dcomp.dll")]
    private static partial int DCompositionCreateDevice(nint dxgi, in Guid iid, out nint device);
}
