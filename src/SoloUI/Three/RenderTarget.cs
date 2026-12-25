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
    // Where a smoothed scene is drawn before it reaches the texture.
    private int _many, _manyColors, _manyDepths, _samples;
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

    /// <summary>Gets or sets how many samples of a pixel smooth the edges of meshes, or 0. The next <see cref="Bind"/> applies it. Only a
    /// target with one color attachment can have samples, and a graphics card may give fewer than are asked for.</summary>
    public int Samples
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (value > 0 && _textures.Length > 1)
            {
                throw new NotSupportedException("A render target with several color attachments has no samples.");
            }
            field = value;
        }
    }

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
            (Width, Height, _samples) = (width, height, 0);
        }
        finally
        {
            GL.BindFramebuffer(draw, previous);
            GL.BindTexture(TextureTarget.Texture2D, texture);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
        }
    }

    /// <summary>Binds this target and its viewport. What is drawn with <see cref="Samples"/> reaches the texture with
    /// <see cref="Resolve"/>.</summary>
    public void Bind()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool smooth = Samples > 0 && ExternalFramebuffer is null;
        if (smooth) { AllocateSamples(); }
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, smooth ? _many : ExternalFramebuffer ?? _framebuffer);
        GL.Viewport(0, 0, Width, Height);
    }

    private void AllocateSamples()
    {
        GL.GetInteger(GetPName.MaxSamples, out int most);
        int samples = Math.Min(Samples, most);
        if (samples == _samples) { return; }
        if (_many == 0) { (_many, _manyColors, _manyDepths) = (GL.GenFramebuffer(), GL.GenRenderbuffer(), GL.GenRenderbuffer()); }
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _many);
        Attach(_manyColors, FramebufferAttachment.ColorAttachment0, _hdr ? RenderbufferStorage.Rgba16f : RenderbufferStorage.Rgba8);
        if (_depth != 0) { Attach(_manyDepths, FramebufferAttachment.DepthAttachment, RenderbufferStorage.DepthComponent24); }
        if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != FramebufferErrorCode.FramebufferComplete)
        {
            throw new InvalidOperationException($"Incomplete {Width} x {Height} render target with {samples} samples.");
        }
        _samples = samples;

        void Attach(int buffer, FramebufferAttachment where, RenderbufferStorage format)
        {
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, buffer);
            GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, samples, format, Width, Height);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, where, RenderbufferTarget.Renderbuffer, buffer);
        }
    }

    /// <summary>Brings what was drawn with <see cref="Samples"/> into the texture. Without samples it is there already.
    /// <see cref="RenderPipeline"/> does this for its scene.</summary>
    public void Resolve()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Samples == 0 || _samples == 0) { return; }
        GL.GetInteger(GetPName.ReadFramebufferBinding, out int read);
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int draw);
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _many);
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _framebuffer);
        GL.BlitFramebuffer(0, 0, Width, Height, 0, 0, Width, Height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw);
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
        if (_many != 0)
        {
            GL.DeleteFramebuffer(_many);
            GL.DeleteRenderbuffer(_manyColors);
            GL.DeleteRenderbuffer(_manyDepths);
        }
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}

/// <summary>Classic Three render target backed by the active OpenGL context.</summary>
public sealed class WebGLRenderTarget(int width, int height, bool depth = true, bool hdr = false)
    : RenderTarget(width, height, depth, hdr);
