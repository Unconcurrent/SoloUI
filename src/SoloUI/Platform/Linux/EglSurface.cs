using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class EglSurface : GLSurface
{
    private const int _none = 0x3038;
    private const uint _xcb = 0x31dc;
    private const uint _wayland = 0x31d8;
    private static readonly Dictionary<nint, int> _users = [];
    private nint _display;
    private nint _context;
    private nint _surface;
    private nint _waylandWindow;
    private Size _size;
    private bool _sync;
    private readonly Action<bool>? _beforeSwap;

    internal EglSurface(nint connection, int screen, uint window, uint visual, nint waylandSurface,
        Action<bool>? beforeSwap, Size initialSize = default)
    {
        _beforeSwap = beforeSwap;
        try
        {
            bool wayland = waylandSurface != 0;
            var get = (delegate* unmanaged<uint, nint, int*, nint>)Required("eglGetPlatformDisplayEXT");
            int* attributes = stackalloc int[] { 0x31de, screen, _none };
            nint display = get(wayland ? _wayland : _xcb, connection, wayland ? null : attributes);
            Require(display != 0, wayland ? "Wayland EGL display" : "EGL_EXT_platform_xcb");
            if (!_users.TryGetValue(display, out int users)) { Require(Initialize(display, null, null) != 0, "eglInitialize"); }
            _users[display] = users + 1;
            _display = display;
            Require(BindApi(0x30a2) != 0, "desktop OpenGL");
            int* config = stackalloc int[]
            {
                0x3033, 4, 0x3040, 8, 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3025, 24,
                0x302e, wayland ? -1 : (int)visual, _none
            };
            Require(ChooseConfig(display, config, out nint selected, 1, out int count) != 0 && count > 0, "EGL window format");
            if (wayland)
            {
                // Mesa can retain the initial drawable size until the first swap.
                _size = initialSize;
                _waylandWindow = CreateWindow(waylandSurface, initialSize.Width, initialSize.Height);
                Require(_waylandWindow != 0, "wl_egl_window_create");
            }
            var create = (delegate* unmanaged<nint, nint, nint, int*, nint>)Required("eglCreatePlatformWindowSurfaceEXT");
            _surface = create(display, selected, wayland ? _waylandWindow : (nint)(&window), null);
            Require(_surface != 0, "EGL window surface");
            int* profile = stackalloc int[] { 0x3098, 4, 0x30fb, 1, 0x30fd, 1, _none };
            _context = CreateContext(display, selected, 0, profile);
            Require(_context != 0, "OpenGL 4.1 core context");
            MakeCurrent(initialSize);
            Load();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static nint Required(string name)
    {
        nint function = Address(name);
        Require(function != 0, name);
        return function;
    }

    private static void Require(bool valid, string operation)
    {
        if (!valid) { throw new InvalidOperationException($"{operation} failed with EGL error 0x{GetError():x}"); }
    }

    public override nint GetProcAddress(string procName) => Address(procName);

    internal override void MakeCurrent(Size size)
    {
        if (_waylandWindow != 0 && _size != size)
        {
            ResizeWindow(_waylandWindow, size.Width, size.Height, 0, 0);
            _size = size;
        }
        if (Current() != _context) { Require(Bind(_display, _surface, _surface, _context) != 0, "eglMakeCurrent"); }
    }

    internal override void SetVSync(bool enabled)
    {
        // Wayland paces through wl_surface.frame without blocking the event loop in EGL.
        Require(SwapInterval(_display, enabled && _waylandWindow == 0 ? 1 : 0) != 0, "eglSwapInterval");
        _sync = enabled;
    }

    internal override void Swap()
    {
        _beforeSwap?.Invoke(_sync);
        Require(SwapBuffers(_display, _surface) != 0, "eglSwapBuffers");
    }

    public override void Dispose()
    {
        if (_display == 0) { return; }
        if (_context != 0 && Current() == _context) { _ = Bind(_display, 0, 0, 0); }
        if (_context != 0) { _ = DestroyContext(_display, _context); }
        if (_surface != 0) { _ = DestroySurface(_display, _surface); }
        if (_waylandWindow != 0) { DestroyWindow(_waylandWindow); }
        if (--_users[_display] == 0)
        {
            _users.Remove(_display);
            _ = Terminate(_display);
        }
        _display = 0;
    }

    private const string _egl = "libEGL.so.1";
    private const string _wl = "libwayland-egl.so.1";
    [LibraryImport(_egl, EntryPoint = "eglGetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Address(string name);
    [LibraryImport(_egl, EntryPoint = "eglInitialize")]
    private static partial int Initialize(nint display, int* major, int* minor);
    [LibraryImport(_egl, EntryPoint = "eglBindAPI")]
    private static partial int BindApi(uint api);
    [LibraryImport(_egl, EntryPoint = "eglGetCurrentContext")]
    private static partial nint Current();
    [LibraryImport(_egl, EntryPoint = "eglChooseConfig")]
    private static partial int ChooseConfig(nint display, int* attributes, out nint config, int limit, out int count);
    [LibraryImport(_egl, EntryPoint = "eglCreateContext")]
    private static partial nint CreateContext(nint display, nint config, nint share, int* attributes);
    [LibraryImport(_egl, EntryPoint = "eglMakeCurrent")]
    private static partial int Bind(nint display, nint draw, nint read, nint context);
    [LibraryImport(_egl, EntryPoint = "eglSwapInterval")]
    private static partial int SwapInterval(nint display, int interval);
    [LibraryImport(_egl, EntryPoint = "eglSwapBuffers")]
    private static partial int SwapBuffers(nint display, nint surface);
    [LibraryImport(_egl, EntryPoint = "eglDestroyContext")]
    private static partial int DestroyContext(nint display, nint context);
    [LibraryImport(_egl, EntryPoint = "eglDestroySurface")]
    private static partial int DestroySurface(nint display, nint surface);
    [LibraryImport(_egl, EntryPoint = "eglTerminate")]
    private static partial int Terminate(nint display);
    [LibraryImport(_egl, EntryPoint = "eglGetError")]
    private static partial int GetError();
    [LibraryImport(_wl, EntryPoint = "wl_egl_window_create")]
    private static partial nint CreateWindow(nint surface, int width, int height);
    [LibraryImport(_wl, EntryPoint = "wl_egl_window_resize")]
    private static partial void ResizeWindow(nint window, int width, int height, int dx, int dy);
    [LibraryImport(_wl, EntryPoint = "wl_egl_window_destroy")]
    private static partial void DestroyWindow(nint window);
}
