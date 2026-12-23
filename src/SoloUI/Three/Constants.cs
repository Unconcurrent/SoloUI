using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Typed values for the Three constants used by the desktop renderer.</summary>
public static class Constants
{
    /// <summary>Use the ACES display curve.</summary>
    public const ToneMapping ACESFilmicToneMapping = ToneMapping.AcesFilmic;
    /// <summary>Keep the output intensity unmodified.</summary>
    public const ToneMapping NoToneMapping = ToneMapping.None;
    /// <summary>Encode for sRGB output.</summary>
    public const ColorSpace SRGBColorSpace = ColorSpace.Srgb;
    /// <summary>Preserve raw channels.</summary>
    public const ColorSpace NoColorSpace = ColorSpace.None;
    /// <summary>Render back faces.</summary>
    public const Side BackSide = Side.Back;
    /// <summary>Render both sides.</summary>
    public const Side DoubleSide = Side.DoubleSide;
    /// <summary>Accumulate light.</summary>
    public const Blending AdditiveBlending = Blending.Additive;
    /// <summary>Use custom blend factors.</summary>
    public const Blending CustomBlending = Blending.Custom;
    /// <summary>Disable blending.</summary>
    public const Blending NoBlending = Blending.None;
    /// <summary>Keep the full source contribution.</summary>
    public const BlendingFactor OneFactor = BlendingFactor.One;
    /// <summary>Scale the destination by source transparency.</summary>
    public const BlendingFactor OneMinusSrcAlphaFactor = BlendingFactor.OneMinusSrcAlpha;
    /// <summary>Mark a frequently edited stream.</summary>
    public const BufferUsageHint DynamicDrawUsage = BufferUsageHint.DynamicDraw;
    /// <summary>Filter within one level.</summary>
    public const TextureMinFilter LinearFilter = TextureMinFilter.Linear;
    /// <summary>Interpolate across mip levels.</summary>
    public const TextureMinFilter LinearMipmapLinearFilter = TextureMinFilter.LinearMipmapLinear;
    /// <summary>Tile coordinates periodically.</summary>
    public const TextureWrapMode RepeatWrapping = TextureWrapMode.Repeat;
    /// <summary>Four color components.</summary>
    public const PixelFormat RGBAFormat = PixelFormat.Rgba;
    /// <summary>Single-channel texture.</summary>
    public const PixelFormat RedFormat = PixelFormat.Red;
    /// <summary>Half-precision texture component.</summary>
    public const PixelType HalfFloatType = PixelType.HalfFloat;
    /// <summary>Eight-bit texture component.</summary>
    public const PixelType UnsignedByteType = PixelType.UnsignedByte;
    /// <summary>Linear comparison filtering for a depth texture.</summary>
    public const TextureMinFilter PCFShadowMap = TextureMinFilter.Linear;
}
