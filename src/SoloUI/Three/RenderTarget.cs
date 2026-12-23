using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Linear OpenGL color target with optional depth storage. Owns its attachments.</summary>
public sealed class RenderTarget : IDisposable
{
    private readonly int _framebuffer;
    private readonly int _depth;
    private readonly bool _hdr;
    private bool _disposed;

    /// <summary>Allocates a render target in the current context.</summary>
    public RenderTarget(int width, int height, bool depth = true, bool hdr = true)
    {
        _hdr = hdr;
        _framebuffer = GL.GenFramebuffer();
        Texture = GL.GenTexture();
        _depth = depth ? GL.GenRenderbuffer() : 0;
        try { SetSize(width, height); }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Gets the GL name of the owned color texture.</summary>
    public int Texture { get; }
    /// <summary>Gets the pixel width.</summary>
    public int Width { get; private set; }
    /// <summary>Gets the pixel height.</summary>
    public int Height { get; private set; }

    /// <summary>Reallocates only when the dimensions change.</summary>
    public void SetSize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (Width == width && Height == height) { return; }
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int previous);
        GL.GetInteger(GetPName.TextureBinding2D, out int texture);
        GL.GetInteger(GetPName.RenderbufferBinding, out int renderbuffer);
        const FramebufferTarget draw = FramebufferTarget.DrawFramebuffer;
        try
        {
            GL.BindFramebuffer(draw, _framebuffer);
            GL.BindTexture(TextureTarget.Texture2D, Texture);
            GL.TexImage2D(TextureTarget.Texture2D, 0, _hdr ? PixelInternalFormat.Rgba16f : PixelInternalFormat.Rgba8,
                width, height, 0, PixelFormat.Rgba, PixelType.Float, 0);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.FramebufferTexture2D(draw, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, Texture, 0);
            if (_depth != 0)
            {
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
                GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, width, height);
                GL.FramebufferRenderbuffer(draw, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _depth);
            }
            if (GL.CheckFramebufferStatus(draw) != FramebufferErrorCode.FramebufferComplete)
            {
                throw new InvalidOperationException($"Incomplete {width} x {height} render target.");
            }
            (Width, Height) = (width, height);
        }
        finally
        {
            GL.BindFramebuffer(draw, previous);
            GL.BindTexture(TextureTarget.Texture2D, texture);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
        }
    }

    /// <summary>Binds this target and its viewport.</summary>
    public void Bind()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        GL.Viewport(0, 0, Width, Height);
    }

    /// <summary>Releases all attachments on their owning context.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        if (_depth != 0) { GL.DeleteRenderbuffer(_depth); }
        GL.DeleteTexture(Texture);
        GL.DeleteFramebuffer(_framebuffer);
        _disposed = true;
    }
}
