using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Linear OpenGL color target with optional depth storage. Owns its attachments.</summary>
public class RenderTarget : IDisposable
{
    private readonly int _framebuffer;
    private readonly int _depth;
    private readonly int[] _textures;
    private readonly DrawBuffersEnum[] _outputs;
    private readonly bool _hdr;
    private bool _disposed;

    /// <summary>Allocates a render target in the current context.</summary>
    public RenderTarget(int width, int height, bool depth = true, bool hdr = true, int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        GL.GetInteger(GetPName.MaxDrawBuffers, out int max);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, max);
        _textures = new int[count];
        _outputs = new DrawBuffersEnum[count];
        _hdr = hdr;
        _framebuffer = GL.GenFramebuffer();
        GL.GenTextures(count, _textures);
        _depth = depth ? GL.GenRenderbuffer() : 0;
        try { SetSize(width, height); }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal int? ExternalFramebuffer { get; set; }

    /// <summary>Gets the GL name of the owned color texture.</summary>
    public int Texture => _textures[0];

    /// <summary>Gets all color attachments, ordered by fragment output location.</summary>
    public ReadOnlySpan<int> Textures => _textures;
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
            for (int i = 0; i < _textures.Length; i++)
            {
                GL.BindTexture(TextureTarget.Texture2D, _textures[i]);
                GL.TexImage2D(TextureTarget.Texture2D, 0, _hdr ? PixelInternalFormat.Rgba16f : PixelInternalFormat.Rgba8,
                    width, height, 0, PixelFormat.Rgba, PixelType.Float, 0);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                GL.FramebufferTexture2D(draw, FramebufferAttachment.ColorAttachment0 + i,
                    TextureTarget.Texture2D, _textures[i], 0);
                _outputs[i] = DrawBuffersEnum.ColorAttachment0 + i;
            }
            GL.DrawBuffers(_outputs.Length, _outputs);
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
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, ExternalFramebuffer ?? _framebuffer);
        GL.Viewport(0, 0, Width, Height);
    }

    /// <summary>Reads an explicit RGBA8 sample in OpenGL bottom-to-top order. Keep this off the frame presentation path.</summary>
    public byte[] ReadPixels(int x, int y, int width, int height, int attachment = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, Width - x);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, Height - y);
        ArgumentOutOfRangeException.ThrowIfNegative(attachment);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(attachment, _textures.Length);
        byte[] data = new byte[checked(width * height * 4)];
        GL.GetInteger(GetPName.ReadFramebufferBinding, out int previous);
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, ExternalFramebuffer ?? _framebuffer);
        GL.GetInteger(GetPName.ReadBuffer, out int priorOutput);
        GL.GetInteger(GetPName.PackRowLength, out int stride);
        GL.GetInteger(GetPName.PackAlignment, out int align);
        GL.GetInteger(GetPName.PackSkipPixels, out int skipX);
        GL.GetInteger(GetPName.PackSkipRows, out int skipY);
        GL.GetInteger(GetPName.PixelPackBufferBinding, out int buffer);
        try
        {
            GL.BindBuffer(BufferTarget.PixelPackBuffer, 0);
            GL.PixelStore(PixelStoreParameter.PackRowLength, 0);
            GL.PixelStore(PixelStoreParameter.PackAlignment, 4);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, 0);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, 0);
            GL.ReadBuffer(ExternalFramebuffer == 0 ? ReadBufferMode.Back : ReadBufferMode.ColorAttachment0 + attachment);
            GL.ReadPixels(x, y, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
            return data;
        }
        finally
        {
            GL.BindBuffer(BufferTarget.PixelPackBuffer, buffer);
            GL.PixelStore(PixelStoreParameter.PackRowLength, stride);
            GL.PixelStore(PixelStoreParameter.PackAlignment, align);
            GL.PixelStore(PixelStoreParameter.PackSkipPixels, skipX);
            GL.PixelStore(PixelStoreParameter.PackSkipRows, skipY);
            GL.ReadBuffer((ReadBufferMode)priorOutput);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, previous);
        }
    }

    /// <summary>Releases all attachments on their owning context.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        if (_depth != 0) { GL.DeleteRenderbuffer(_depth); }
        GL.DeleteTextures(_textures.Length, _textures);
        GL.DeleteFramebuffer(_framebuffer);
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}

/// <summary>Classic Three render target backed by the active OpenGL context.</summary>
public sealed class WebGLRenderTarget(int width, int height, bool depth = true, bool hdr = false)
    : RenderTarget(width, height, depth, hdr);
