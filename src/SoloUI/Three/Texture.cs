using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>OpenGL texture owned by one graphics context.</summary>
public abstract class Texture : IDisposable
{
    private readonly TextureTarget _target;
    private bool _disposed;

    /// <summary>Creates storage for the specified texture target.</summary>
    protected Texture(TextureTarget target)
    {
        _target = target;
        Handle = GL.GenTexture();
    }

    /// <summary>Gets the native texture name.</summary>
    public int Handle { get; }

    /// <summary>Binds the texture to the selected sampler unit.</summary>
    public void Bind(int unit = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.ActiveTexture(TextureUnit.Texture0 + unit);
        GL.BindTexture(_target, Handle);
    }

    /// <summary>Sets horizontal and vertical addressing and minification on a complete texture.</summary>
    public void SetWrapping(TextureWrapMode wrapS, TextureWrapMode wrapT, TextureMinFilter minFilter)
    {
        Bind();
        GL.TexParameter(_target, TextureParameterName.TextureWrapS, (int)wrapS);
        GL.TexParameter(_target, TextureParameterName.TextureWrapT, (int)wrapT);
        GL.TexParameter(_target, TextureParameterName.TextureMinFilter, (int)minFilter);
        if (minFilter is not (TextureMinFilter.Linear or TextureMinFilter.Nearest))
            GL.GenerateMipmap((GenerateMipmapTarget)_target);
    }

    /// <summary>Configures sampling and optionally generates a full mip chain.</summary>
    public void SetSampling(bool repeat = false, bool mipmaps = false)
    {
        Bind();
        var wrap = repeat ? TextureWrapMode.Repeat : TextureWrapMode.ClampToEdge;
        GL.TexParameter(_target, TextureParameterName.TextureWrapS, (int)wrap);
        GL.TexParameter(_target, TextureParameterName.TextureWrapT, (int)wrap);
        if (_target != TextureTarget.Texture2D) { GL.TexParameter(_target, TextureParameterName.TextureWrapR, (int)wrap); }
        var filter = mipmaps ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.Linear;
        GL.TexParameter(_target, TextureParameterName.TextureMinFilter, (int)filter);
        if (mipmaps) { GL.GenerateMipmap((GenerateMipmapTarget)_target); }
    }

    /// <summary>Deletes the texture on its owning context.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        GL.DeleteTexture(Handle);
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    internal static void CheckLength(int length, int width, int height, int depth, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        if (length != checked(width * height * depth * channels))
            throw new ArgumentException("Pixel count and dimensions do not match.", nameof(length));
    }
}

/// <summary>Two-dimensional RGBA or half-precision red data.</summary>
public sealed class DataTexture : Texture
{
    /// <summary>Uploads tightly packed RGBA8, optionally decoding sRGB during sampling.</summary>
    public DataTexture(byte[] pixels, int width, int height, bool srgb = false) : base(TextureTarget.Texture2D)
    {
        try
        {
            CheckLength(pixels.Length, width, height, 1, 4);
            SetSampling();
            var format = srgb ? PixelInternalFormat.Srgb8Alpha8 : PixelInternalFormat.Rgba8;
            GL.TexImage2D(TextureTarget.Texture2D, 0, format, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Uploads a packed red-channel half-float field.</summary>
    public DataTexture(Half[] pixels, int width, int height) : base(TextureTarget.Texture2D)
    {
        try
        {
            CheckLength(pixels.Length, width, height, 1, 1);
            SetSampling();
            GL.GetInteger(GetPName.UnpackAlignment, out int previous);
            GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            try
            {
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R16f, width, height, 0,
                    PixelFormat.Red, PixelType.HalfFloat, pixels);
            }
            finally { GL.PixelStore(PixelStoreParameter.UnpackAlignment, previous); }
        }
        catch
        {
            Dispose();
            throw;
        }
    }
}

/// <summary>Repeatable single-channel volume for noise and relief sampling.</summary>
public sealed class Data3DTexture : Texture
{
    /// <summary>Uploads tightly packed R8 slices on the current context.</summary>
    public Data3DTexture(byte[] voxels, int width, int height, int depth) : base(TextureTarget.Texture3D)
    {
        try
        {
            CheckLength(voxels.Length, width, height, depth, 1);
            SetSampling(repeat: true);
            GL.GetInteger(GetPName.UnpackAlignment, out int previous);
            GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            try
            {
                GL.TexImage3D(TextureTarget.Texture3D, 0, PixelInternalFormat.R8, width, height, depth, 0,
                    PixelFormat.Red, PixelType.UnsignedByte, voxels);
            }
            finally { GL.PixelStore(PixelStoreParameter.UnpackAlignment, previous); }
        }
        catch
        {
            Dispose();
            throw;
        }
    }
}

/// <summary>Premultiplied BGRA from a SoloUI bitmap, with row zero at the top.</summary>
public sealed class CanvasTexture : Texture
{
    /// <summary>Rasterizes a logical canvas into a texture, using the running application's text and glyph support.</summary>
    public static CanvasTexture Paint(int width, int height, float scale, Action<Drawing.Canvas> paint)
    {
        ArgumentNullException.ThrowIfNull(paint);
        if (Application.Current is not { } app || !app.Dispatcher.CheckAccess())
            throw new InvalidOperationException("Paint the texture on the UI thread of a running application.");
        using var bitmap = new Drawing.Bitmap(width, height);
        var text = new Text.TextRenderer(app.TextLayouts, scale, Theme.Black);
        var canvas = new Drawing.Canvas(bitmap, text);
        System.Drawing.Rectangle[] damage = [new(0, 0, width, height)];
        canvas.BeginPaint(default, scale, damage);
        try { paint(canvas); }
        finally { canvas.EndPaint(); }
        return new CanvasTexture(bitmap);
    }

    /// <summary>Creates a linear-sampled copy of the bitmap's encoded pixels.</summary>
    public CanvasTexture(Drawing.Bitmap source) : base(TextureTarget.Texture2D)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(source);
            SetSampling();
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, source.Width, source.Height, 0,
                PixelFormat.Bgra, PixelType.UnsignedByte, source.Pixels.ToArray());
        }
        catch
        {
            Dispose();
            throw;
        }
    }
}

/// <summary>Six square faces suitable for environment rendering and sampling.</summary>
public sealed class CubeTexture : Texture
{
    /// <summary>Allocates six linear half-float RGBA faces.</summary>
    public CubeTexture(int size) : base(TextureTarget.TextureCubeMap)
    {
        try
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
            SetSampling();
            for (int i = 0; i < 6; i++)
            {
                GL.TexImage2D(TextureTarget.TextureCubeMapPositiveX + i, 0, PixelInternalFormat.Rgba16f, size, size,
                    0, PixelFormat.Rgba, PixelType.Float, 0);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }
}
