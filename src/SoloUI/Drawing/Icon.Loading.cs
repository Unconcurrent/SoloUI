namespace SoloUI.Drawing;

public sealed partial class Icon
{
    /// <summary>Loads SVG, PNG or JPEG artwork and retains its file origin for design tools.</summary>
    /// <remarks>SVG files use the .svg extension; PNG/JPEG are identified by their encoded signature.</remarks>
    public static Result<Icon, ImageDecodeException> FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string absolute = Path.GetFullPath(path);
        try
        {
            using FileStream stream = File.OpenRead(absolute);
            return LoadOrigin(stream, new(ArtworkOriginKind.File, absolute, isVector: IsSvg(absolute)));
        }
        catch (IOException error) { return ReadFailed(error); }
        catch (UnauthorizedAccessException error) { return ReadFailed(error); }
    }

    /// <summary>Loads SVG, PNG or JPEG from an embedded resource in the supplied type's assembly.</summary>
    /// <remarks>The type and resource name are retained for design tools; SVG resources use the .svg suffix.</remarks>
    public static Result<Icon, ImageDecodeException> FromResource(Type resourceOwner, string name)
    {
        ArgumentNullException.ThrowIfNull(resourceOwner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        try
        {
            using Stream? stream = resourceOwner.Assembly.GetManifestResourceStream(name);
            return stream is null ? new(new ImageDecodeException("The icon resource was not found."))
                : LoadOrigin(stream, new(ArtworkOriginKind.Resource, name, resourceOwner, IsSvg(name)));
        }
        catch (IOException error) { return ReadFailed(error); }
        catch (UnauthorizedAccessException error) { return ReadFailed(error); }
    }

    private static bool IsSvg(string name) => Path.GetExtension(name).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    private static Result<Icon, ImageDecodeException> LoadOrigin(Stream stream, ArtworkOrigin origin)
    {
        if (origin.IsVector)
        {
            using StreamReader reader = new(stream, leaveOpen: true);
            Result<Icon, ImageDecodeException> result = FromSvg(reader.ReadToEnd());
            if (!result.IsSuccess) { return result; }
            return new(new Icon(result.Value.Vector ?? throw new InvalidOperationException("An SVG import has no geometry."))
            {
                Origin = origin,
            });
        }
        Result<Bitmap, ImageDecodeException> bitmap = Bitmap.Load(stream);
        if (!bitmap.IsSuccess) { return new(bitmap.Error); }
        return new(new Icon(bitmap.Value) { Origin = origin });
    }

    private static Result<Icon, ImageDecodeException> ReadFailed(Exception error)
        => new(new ImageDecodeException("The icon artwork could not be read.", error));
}
