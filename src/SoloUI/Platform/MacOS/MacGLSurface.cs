using System.Drawing;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacWindow : IGraphicsWindow
{
    public GLSurface OpenGraphics() => new MacGLSurface(View);
}

internal sealed unsafe partial class MacGLSurface : GLSurface
{
    private readonly nint _library;
    private readonly nint _context;
    private Size _drawable;
    private bool _disposed;

    internal MacGLSurface(nint view)
    {
        _library = NativeLibrary.Load("/System/Library/Frameworks/OpenGL.framework/OpenGL");
        try
        {
            // NSOpenGLProfileVersion4_1Core, double buffering, 24-bit color and depth, 8-bit alpha.
            uint* attributes = stackalloc uint[] { 99, 0x4100, 5, 8, 24, 11, 8, 12, 24, 0 };
            nint format = Get(Get(Class("NSOpenGLPixelFormat"), Selector("alloc")), Selector("initWithAttributes:"), (nint)attributes);
            if (format == 0) { throw new InvalidOperationException("AppKit has no OpenGL 4.1 pixel format."); }
            try
            {
                _context = InitContext(Get(Class("NSOpenGLContext"), Selector("alloc")), Selector("initWithFormat:shareContext:"),
                    format, 0);
            }
            finally { Send(format, Selector("release")); }
            if (_context == 0) { throw new InvalidOperationException("AppKit could not open the GL context."); }
            Send(view, Selector("setWantsBestResolutionOpenGLSurface:"), (byte)1);
            Send(_context, Selector("setView:"), view);
            MakeCurrent(new Size(1, 1));
            Load();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public override nint GetProcAddress(string procName) =>
        NativeLibrary.TryGetExport(_library, procName, out var address) ? address : 0;

    internal override void MakeCurrent(Size size)
    {
        Send(_context, Selector("makeCurrentContext"));
        if (size == _drawable) { return; }
        Send(_context, Selector("update"));
        _drawable = size;
    }

    internal override void SetVSync(bool enabled)
    {
        const int swapInterval = 222;
        int interval = enabled ? 1 : 0;
        Send(_context, Selector("setValues:forParameter:"), (nint)(&interval), swapInterval);
    }

    internal override void Swap() => Send(_context, Selector("flushBuffer"));

    public override void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_context != 0)
        {
            nint type = Class("NSOpenGLContext");
            if (Get(type, Selector("currentContext")) == _context) { Send(type, Selector("clearCurrentContext")); }
            Send(_context, Selector("clearDrawable"));
            Send(_context, Selector("release"));
        }
        NativeLibrary.Free(_library);
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint InitContext(nint receiver, nint selector, nint format, nint shared);
}
