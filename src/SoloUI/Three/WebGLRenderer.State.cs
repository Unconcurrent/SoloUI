using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Output transfer function.</summary>
public enum ColorSpace
{
    /// <summary>Preserve linear components.</summary>
    None,
    /// <summary>Encode linear values for an sRGB display.</summary>
    Srgb
}

/// <summary>Display transform applied before color encoding.</summary>
public enum ToneMapping
{
    /// <summary>No display transform.</summary>
    None,
    /// <summary>ACES filmic curve with exposure compensation.</summary>
    AcesFilmic
}

public partial class WebGLRenderer
{
    private readonly Color _clearColor = new(0);
    private double _clearAlpha = 1, _pixelRatio = 1;
    private int _width, _height;
    private readonly int[] _viewport = new int[4];
    private readonly int[] _original = new int[4];
    private int _originalDraw, _originalRead;
    private RenderTarget? _target;
    private readonly int[] _clipBounds = new int[4];
    private bool _clipEnabled;

    /// <summary>Gets or sets the output transfer function.</summary>
    public ColorSpace OutputColorSpace { get; set; } = ColorSpace.Srgb;
    /// <summary>Gets or sets the display transform.</summary>
    public ToneMapping ToneMapping { get; set; }
    /// <summary>Gets or sets exposure for the ACES filmic curve.</summary>
    public double ToneMappingExposure { get; set; } = 1;
    /// <summary>Gets or sets whether each scene starts with a clear. Off for layered SoloUI draws.</summary>
    public bool AutoClear { get; set; }

    /// <summary>Gets the active offscreen target or null for the caller's framebuffer.</summary>
    public RenderTarget? GetRenderTarget() => _target;

    /// <summary>Associates a classic target with a borrowed draw framebuffer. Null restores its own attachments.</summary>
    public void SetRenderTargetFramebuffer(WebGLRenderTarget target, int? framebuffer)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (framebuffer < 0) throw new ArgumentOutOfRangeException(nameof(framebuffer));
        target.ExternalFramebuffer = framebuffer;
        if (_target == target) target.Bind();
    }

    /// <summary>Selects an offscreen target or restores the viewport that preceded the first target.</summary>
    public void SetRenderTarget(RenderTarget? target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_target is null)
        {
            if (target is null) return;
            GL.GetInteger(GetPName.DrawFramebufferBinding, out _originalDraw);
            GL.GetInteger(GetPName.ReadFramebufferBinding, out _originalRead);
            GL.GetInteger(GetPName.Viewport, _original);
            _clipEnabled = GL.IsEnabled(EnableCap.ScissorTest);
            GL.GetInteger(GetPName.ScissorBox, _clipBounds);
        }
        if (target is null)
        {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _originalDraw);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _originalRead);
            GL.Viewport(_original[0], _original[1], _original[2], _original[3]);
            GL.Scissor(_clipBounds[0], _clipBounds[1], _clipBounds[2], _clipBounds[3]);
            if (_clipEnabled) GL.Enable(EnableCap.ScissorTest);
            else GL.Disable(EnableCap.ScissorTest);
        }
        else
        {
            target.Bind();
            GL.Disable(EnableCap.ScissorTest);
        }
        _target = target;
    }

    /// <summary>Reads an explicit RGBA8 region on the owning graphics thread.</summary>
    public ValueTask<byte[]> ReadRenderTargetPixelsAsync(RenderTarget target, int x, int y, int width, int height, int attachment = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(target);
        return ValueTask.FromResult(target.ReadPixels(x, y, width, height, attachment));
    }

    /// <summary>Stores the linear background color and alpha.</summary>
    public void SetClearColor(Color color, double alpha = 1)
    {
        _clearColor.Copy(color);
        _clearAlpha = alpha;
    }

    /// <summary>Copies the background color into the destination.</summary>
    public Color GetClearColor(Color target) => target.Copy(_clearColor);
    /// <summary>Sets the alpha for subsequent clears.</summary>
    public void SetClearAlpha(double alpha) => _clearAlpha = alpha;
    /// <summary>Returns the alpha used when clearing.</summary>
    public double GetClearAlpha() => _clearAlpha;

    /// <summary>Clears selected buffers in the active viewport's scissor.</summary>
    public void Clear(bool color = true, bool depth = true, bool stencil = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.ClearColor((float)_clearColor.R, (float)_clearColor.G, (float)_clearColor.B, (float)_clearAlpha);
        if (depth) GL.DepthMask(true);
        GL.Clear((color ? ClearBufferMask.ColorBufferBit : 0) | (depth ? ClearBufferMask.DepthBufferBit : 0) |
            (stencil ? ClearBufferMask.StencilBufferBit : 0));
    }

    /// <summary>Returns physical pixels per logical pixel.</summary>
    public double GetPixelRatio() => _pixelRatio;

    /// <summary>Adjusts display scale without resizing the native window.</summary>
    public void SetPixelRatio(double ratio)
    {
        if (!double.IsFinite(ratio) || ratio <= 0) throw new ArgumentOutOfRangeException(nameof(ratio));
        _pixelRatio = ratio;
        if (_width > 0) SetSize(_width, _height);
    }

    /// <summary>Sets the logical dimensions of a standalone renderer.</summary>
    public void SetSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        (_width, _height) = (width, height);
        if (_target is null) GL.Viewport(0, 0, (int)(width * _pixelRatio), (int)(height * _pixelRatio));
    }

    /// <summary>Writes physical dimensions into the destination.</summary>
    public Vector2 GetDrawingBufferSize(Vector2 destination)
    {
        if (_width > 0) return destination.Set(Math.Floor(_width * _pixelRatio), Math.Floor(_height * _pixelRatio));
        GL.GetInteger(GetPName.Viewport, _viewport);
        return destination.Set(_viewport[2], _viewport[3]);
    }

    /// <summary>Restores common draw state after an external OpenGL pass.</summary>
    public void ResetState()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.UseProgram(0);
        GL.BindVertexArray(0);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.DepthMask(true);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.ProgramPointSize);
    }
}
