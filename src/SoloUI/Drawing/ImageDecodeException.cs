namespace SoloUI.Drawing;

/// <summary>Describes unsupported or invalid encoded image data, or a failure reading that data.</summary>
public sealed class ImageDecodeException : Exception
{
    /// <summary>Creates an image import failure with a default description.</summary>
    public ImageDecodeException() : base("The image could not be decoded.") { }

    /// <summary>Creates an image import failure.</summary>
    public ImageDecodeException(string message) : base(message) { }

    /// <summary>Creates an image import failure retaining its original cause.</summary>
    public ImageDecodeException(string message, Exception innerException) : base(message, innerException) { }
}
