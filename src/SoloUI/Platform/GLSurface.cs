using System.Drawing;
using OpenTK;
using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Platform;

internal interface IGraphicsWindow
{
    GLSurface OpenGraphics();
}

// The native window owns its handle. Release the context before retiring that window.
internal abstract class GLSurface : IBindingsContext, IDisposable
{
    public abstract nint GetProcAddress(string procName);
    internal abstract void MakeCurrent(Size size);
    internal abstract void SetVSync(bool enabled);
    internal abstract void Swap();
    public abstract void Dispose();

    internal void Load()
    {
        GL.LoadBindings(this);
        GL.GetInteger(GetPName.MajorVersion, out int major);
        GL.GetInteger(GetPName.MinorVersion, out int minor);
        if (major < 4 || major == 4 && minor < 1)
        {
            throw new InvalidOperationException($"OpenGL 4.1 core required. Driver reports {major}.{minor}.");
        }
    }
}
