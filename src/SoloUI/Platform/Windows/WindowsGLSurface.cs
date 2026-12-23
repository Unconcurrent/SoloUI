using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsWindow : IGraphicsWindow
{
    public GLSurface OpenGraphics() => new WindowsGLSurface(Handle);
}

internal sealed unsafe partial class WindowsGLSurface : GLSurface
{
    private const string _gl = "opengl32.dll";
    private readonly nint _window;
    private readonly nint _library;
    private readonly nint _dc;
    private nint _context;
    private bool _disposed;

    internal WindowsGLSurface(nint window)
    {
        _window = window;
        _library = NativeLibrary.Load(_gl);
        try
        {
            _dc = GetDC(window);
            if (_dc == 0) { throw new InvalidOperationException("Unable to acquire the OpenGL window DC."); }
            var format = new PixelFormat
            {
                Size = (ushort)sizeof(PixelFormat),
                Version = 1,
                Flags = 0x25, // Draw to window, double buffered, OpenGL.
                ColorBits = 32,
                AlphaBits = 8,
                DepthBits = 24,
                StencilBits = 8
            };
            int id = ChoosePixelFormat(_dc, &format);
            if (id == 0 || SetPixelFormat(_dc, id, &format) == 0)
                throw new InvalidOperationException("Unable to select a double-buffered pixel format.");
            // The WGL context creation extension is available only with a current legacy context.
            _context = CreateContext(_dc);
            MakeCurrent(default);
            var create = (delegate* unmanaged[Stdcall]<nint, nint, int*, nint>)GetProcAddress("wglCreateContextAttribsARB");
            if (create == null) { throw new InvalidOperationException("WGL_ARB_create_context is required."); }
            int* profile = stackalloc int[] { 0x2091, 4, 0x2092, 1, 0x9126, 1, 0 };
            nint core = create(_dc, 0, profile);
            if (core == 0) { throw new InvalidOperationException("WGL could not create an OpenGL 4.1 core context."); }
            _ = Bind(0, 0);
            _ = DeleteContext(_context);
            _context = core;
            MakeCurrent(default);
            Load();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public override nint GetProcAddress(string procName)
    {
        nint address = Address(procName);
        if (address != -1 && (nuint)address > 3) { return address; }
        return NativeLibrary.TryGetExport(_library, procName, out var symbol) ? symbol : 0;
    }

    internal override void MakeCurrent(Size size)
    {
        if (_context == 0 || Current() != _context && Bind(_dc, _context) == 0)
            throw new InvalidOperationException("Cannot activate the window's WGL context.");
    }

    internal override void SetVSync(bool enabled)
    {
        var interval = (delegate* unmanaged[Stdcall]<int, int>)GetProcAddress("wglSwapIntervalEXT");
        if (interval != null && interval(enabled ? 1 : 0) == 0)
            throw new InvalidOperationException("wglSwapIntervalEXT failed.");
    }

    internal override void Swap()
    {
        if (SwapBuffers(_dc) == 0) { throw new InvalidOperationException("SwapBuffers failed."); }
    }

    public override void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_context != 0)
        {
            if (Current() == _context) { _ = Bind(0, 0); }
            _ = DeleteContext(_context);
        }
        if (_dc != 0) { _ = ReleaseDC(_window, _dc); }
        NativeLibrary.Free(_library);
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct PixelFormat
    {
        [FieldOffset(0)] internal ushort Size;
        [FieldOffset(2)] internal ushort Version;
        [FieldOffset(4)] internal uint Flags;
        [FieldOffset(9)] internal byte ColorBits;
        [FieldOffset(16)] internal byte AlphaBits;
        [FieldOffset(23)] internal byte DepthBits;
        [FieldOffset(24)] internal byte StencilBits;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int ChoosePixelFormat(nint dc, PixelFormat* format);
    [LibraryImport("gdi32.dll")]
    private static partial int SetPixelFormat(nint dc, int id, PixelFormat* format);
    [LibraryImport("gdi32.dll")]
    private static partial int SwapBuffers(nint dc);
    [LibraryImport(_gl, EntryPoint = "wglCreateContext")]
    private static partial nint CreateContext(nint dc);
    [LibraryImport(_gl, EntryPoint = "wglGetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Address(string name);
    [LibraryImport(_gl, EntryPoint = "wglMakeCurrent")]
    private static partial int Bind(nint dc, nint context);
    [LibraryImport(_gl, EntryPoint = "wglGetCurrentContext")]
    private static partial nint Current();
    [LibraryImport(_gl, EntryPoint = "wglDeleteContext")]
    private static partial int DeleteContext(nint context);
}
