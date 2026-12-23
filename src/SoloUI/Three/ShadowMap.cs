using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Directional shadow depth texture with hardware percentage-closer filtering.</summary>
public sealed class ShadowMap : IDisposable
{
    private readonly int _framebuffer;
    private bool _disposed;

    /// <summary>Creates the square comparison texture in the current context.</summary>
    public ShadowMap(int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        Size = size;
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int draw);
        GL.GetInteger(GetPName.ReadFramebufferBinding, out int read);
        GL.GetInteger(GetPName.TextureBinding2D, out int previous);
        Texture = GL.GenTexture();
        _framebuffer = GL.GenFramebuffer();
        try
        {
            const TextureTarget target = TextureTarget.Texture2D;
            GL.BindTexture(target, Texture);
            GL.TexImage2D(target, 0, PixelInternalFormat.DepthComponent24, size, size, 0,
                PixelFormat.DepthComponent, PixelType.UnsignedInt, 0);
            GL.TexParameter(target, TextureParameterName.TextureCompareMode, (int)TextureCompareMode.CompareRefToTexture);
            GL.TexParameter(target, TextureParameterName.TextureCompareFunc, (int)DepthFunction.Lequal);
            GL.TexParameter(target, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(target, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(target, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(target, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, target, Texture, 0);
            GL.DrawBuffer(DrawBufferMode.None);
            GL.ReadBuffer(ReadBufferMode.None);
            if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != FramebufferErrorCode.FramebufferComplete)
                throw new InvalidOperationException("Incomplete shadow map.");
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
            GL.BindTexture(TextureTarget.Texture2D, previous);
        }
    }

    /// <summary>Gets the comparison texture for a sampler2DShadow.</summary>
    public int Texture { get; }
    /// <summary>Gets the edge length in physical pixels.</summary>
    public int Size { get; }

    /// <summary>Starts a depth pass. Bind the main target again before shading.</summary>
    public void Bind()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        GL.Viewport(0, 0, Size, Size);
        GL.DepthMask(true);
        GL.Enable(EnableCap.DepthTest);
        GL.Clear(ClearBufferMask.DepthBufferBit);
    }

    /// <summary>Releases both depth resources on their owning context.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        GL.DeleteFramebuffer(_framebuffer);
        GL.DeleteTexture(Texture);
        _disposed = true;
    }
}
