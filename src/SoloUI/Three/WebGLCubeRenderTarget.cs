using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>A depth-buffered cube render target for reflection probes and sky bakes.</summary>
public sealed class WebGLCubeRenderTarget : IDisposable
{
    private readonly int _framebuffer;
    private readonly int _depth;
    private bool _disposed;

    /// <summary>Allocates a linear HDR cube on the current GL context.</summary>
    public WebGLCubeRenderTarget(int size)
    {
        Size = size;
        GL.GetInteger(GetPName.TextureBindingCubeMap, out int cube);
        GL.GetInteger(GetPName.RenderbufferBinding, out int depth);
        try
        {
            Texture = new CubeTexture(size);
            _framebuffer = GL.GenFramebuffer();
            _depth = GL.GenRenderbuffer();
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, size, size);
        }
        finally
        {
            GL.BindTexture(TextureTarget.TextureCubeMap, cube);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
        }
    }

    /// <summary>Gets the width and height of each face.</summary>
    public int Size { get; }
    /// <summary>Gets the texture owned by this target.</summary>
    public CubeTexture Texture { get; }

    /// <summary>Draws faces in +X, -X, +Y, -Y, +Z, -Z order and restores the enclosing target.</summary>
    public void RenderFaces(Action<int> draw, bool mipmaps = true) => Render(draw, 0, 6, mipmaps);

    /// <summary>Draws one face, preserving the others. Generate mipmaps after updating the last face.</summary>
    /// <param name="face">The zero-based face in +X, -X, +Y, -Y, +Z, -Z order.</param>
    /// <param name="draw">Draws the selected face while its framebuffer is bound.</param>
    /// <param name="mipmaps">Whether to generate mipmaps for the entire cube when finished.</param>
    public void RenderFace(int face, Action<int> draw, bool mipmaps = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(face);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(face, 5);
        Render(draw, face, face + 1, mipmaps);
    }

    private void Render(Action<int> draw, int first, int end, bool mipmaps)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(draw);
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int previous);
        GL.GetInteger(GetPName.ReadFramebufferBinding, out int reader);
        GL.GetInteger(GetPName.ActiveTexture, out int unit);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.GetInteger(GetPName.TextureBindingCubeMap, out int cube);
        int[] bounds = new int[4];
        GL.GetInteger(GetPName.Viewport, bounds);
        bool clip = GL.IsEnabled(EnableCap.ScissorTest);
        const FramebufferTarget target = FramebufferTarget.Framebuffer;
        try
        {
            GL.Disable(EnableCap.ScissorTest);
            GL.Viewport(0, 0, Size, Size);
            GL.BindFramebuffer(target, _framebuffer);
            GL.FramebufferRenderbuffer(target, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _depth);
            for (int face = first; face < end; face++)
            {
                GL.FramebufferTexture2D(target, FramebufferAttachment.ColorAttachment0,
                    TextureTarget.TextureCubeMapPositiveX + face, Texture.Handle, 0);
                if (GL.CheckFramebufferStatus(target) != FramebufferErrorCode.FramebufferComplete)
                    throw new InvalidOperationException("Incomplete cube target.");
                GL.DepthMask(true);
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                draw(face);
            }
            Texture.SetSampling(mipmaps: mipmaps);
            GL.Enable(EnableCap.TextureCubeMapSeamless);
        }
        finally
        {
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.TextureCubeMap, cube);
            GL.ActiveTexture((TextureUnit)unit);
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, previous);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, reader);
            GL.Viewport(bounds[0], bounds[1], bounds[2], bounds[3]);
            if (clip) GL.Enable(EnableCap.ScissorTest);
            else GL.Disable(EnableCap.ScissorTest);
        }
    }

    /// <summary>Deletes the cube and its framebuffer on their owning context.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        Texture.Dispose();
        GL.DeleteRenderbuffer(_depth);
        GL.DeleteFramebuffer(_framebuffer);
        _disposed = true;
    }
}

/// <summary>Captures six 90-degree views from one probe position.</summary>
public sealed class CubeCamera(double near, double far, WebGLCubeRenderTarget target) : Object3D
{
    private readonly PerspectiveCamera _lens = new(90, 1, near, far);
    private static readonly Vector3[] _directions = [new(1), new(-1), new(0, 1), new(0, -1), new(0, 0, 1), new(0, 0, -1)];
    private readonly Vector3 _aim = new();

    /// <summary>Gets or sets the caller-owned destination.</summary>
    public WebGLCubeRenderTarget RenderTarget { get; set; } = target;

    /// <summary>Renders linear, untone-mapped environment faces.</summary>
    public void Update(WebGLRenderer renderer, Scene scene)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        var space = renderer.OutputColorSpace;
        var tone = renderer.ToneMapping;
        GetWorldPosition(_lens.Position);
        var rotation = new Quaternion().Write(MatrixWorld.Value.ExtractRotation());
        try
        {
            renderer.OutputColorSpace = ColorSpace.None;
            renderer.ToneMapping = ToneMapping.None;
            RenderTarget.RenderFaces(face =>
            {
                if (face is 2 or 3) _lens.Up.Set(0, 0, face == 2 ? 1 : -1);
                else _lens.Up.Set(0, -1, 0);
                _lens.Up.ApplyQuaternion(rotation);
                _lens.LookAt(_aim.Copy(_directions[face]).ApplyQuaternion(rotation).Add(_lens.Position));
                renderer.Render(scene, _lens);
            });
        }
        finally
        {
            renderer.OutputColorSpace = space;
            renderer.ToneMapping = tone;
        }
    }
}
