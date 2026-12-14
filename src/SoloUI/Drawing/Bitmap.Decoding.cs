using StbImageSharp;
using StbImageSharp.Decoders;

namespace SoloUI.Drawing;

public sealed partial class Bitmap
{
    /// <summary>Decodes PNG or JPEG bytes into an independently owned premultiplied BGRA8 image.</summary>
    /// <remarks>Embedded colour profiles are ignored. Sixteen-bit PNG samples use their high eight bits.</remarks>
    public static Result<Bitmap, ImageDecodeException> Decode(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        bool png = data.StartsWith(signature);
        bool jpeg = data.Length >= 2 && data[0] == 255 && data[1] == 216;
        if (!png && !jpeg) { return new(new ImageDecodeException("The image must be PNG or JPEG.")); }
        try
        {
            using MemoryStream input = new(data.ToArray(), writable: false);
            ImageResult decoded = png ? PngDecoder.Decode(input, ColorComponents.RedGreenBlueAlpha)
                : JpgDecoder.Decode(input, ColorComponents.RedGreenBlueAlpha);

            int length = GetPixelLength(decoded.Width, decoded.Height);
            if (decoded.Data.Length != length) { throw new InvalidDataException("The decoded image size is inconsistent."); }
            Span<byte> pixels = decoded.Data;
            for (int index = 0; index < pixels.Length; index += 4)
            {
                uint alpha = pixels[index + 3];
                byte red = pixels[index];
                pixels[index] = (byte)PixelOperations.Multiply(pixels[index + 2], alpha);
                pixels[index + 1] = (byte)PixelOperations.Multiply(pixels[index + 1], alpha);
                pixels[index + 2] = (byte)PixelOperations.Multiply(red, alpha);
            }

            return new(new Bitmap(decoded));
        }
        catch (InvalidDataException error) { return Failure(error); }
        catch (IOException error) { return Failure(error); }
        catch (ArgumentException error) { return Failure(error); }
        catch (OverflowException error) { return Failure(error); }
        catch (IndexOutOfRangeException error) { return Failure(error); }
    }

    /// <summary>Reads PNG or JPEG data from the stream's current position without closing it.</summary>
    public static Result<Bitmap, ImageDecodeException> Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead) { throw new ArgumentException("The image stream must be readable.", nameof(stream)); }
        try
        {
            using MemoryStream input = new();
            stream.CopyTo(input);
            return Decode(input.GetBuffer().AsSpan(0, checked((int)input.Length)));
        }
        catch (IOException error) { return new(new ImageDecodeException("The image stream could not be read.", error)); }
    }

    /// <summary>Decodes a PNG or JPEG file and records its absolute origin for artwork authoring.</summary>
    public static Result<Bitmap, ImageDecodeException> FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string absolute = Path.GetFullPath(path);
        try
        {
            using FileStream stream = File.OpenRead(absolute);
            return LoadOrigin(stream, new(ArtworkOriginKind.File, absolute));
        }
        catch (IOException error) { return ReadFailed(error); }
        catch (UnauthorizedAccessException error) { return ReadFailed(error); }
    }

    /// <summary>Decodes a PNG or JPEG resource and records its assembly and name.</summary>
    public static Result<Bitmap, ImageDecodeException> FromResource(Type resourceOwner, string name)
    {
        ArgumentNullException.ThrowIfNull(resourceOwner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        try
        {
            using Stream? stream = resourceOwner.Assembly.GetManifestResourceStream(name);
            return stream is null ? new(new ImageDecodeException("The image resource was not found."))
                : LoadOrigin(stream, new(ArtworkOriginKind.Resource, name, resourceOwner));
        }
        catch (IOException error) { return ReadFailed(error); }
        catch (UnauthorizedAccessException error) { return ReadFailed(error); }
    }

    private static Result<Bitmap, ImageDecodeException> LoadOrigin(Stream stream, ArtworkOrigin origin)
    {
        var loaded = Load(stream);
        if (loaded.IsSuccess) { loaded.Value.Origin = origin; }
        return loaded;
    }

    private static Result<Bitmap, ImageDecodeException> ReadFailed(Exception error)
        => new(new ImageDecodeException("The image artwork could not be read.", error));

    private static Result<Bitmap, ImageDecodeException> Failure(Exception error)
        => new(new ImageDecodeException("The encoded image could not be decoded.", error));

    private Bitmap(ImageResult decoded)
    {
        Width = decoded.Width;
        Height = decoded.Height;
        Stride = Width * 4;
        _pixels = decoded.Data;
    }
}
