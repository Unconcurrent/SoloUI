namespace SoloUI.Drawing;

/// <summary>Identifies the original input from which an artwork object can be constructed again.</summary>
public sealed class ArtworkOrigin
{
    internal ArtworkOrigin(ArtworkOriginKind kind, string value, Type? resourceOwner = null, bool isVector = false)
    {
        Kind = kind;
        Value = value;
        ResourceOwner = resourceOwner;
        IsVector = isVector;
    }

    /// <summary>Gets the kind of input from which the artwork was loaded.</summary>
    public ArtworkOriginKind Kind { get; }

    /// <summary>Gets the file path, resource name, catalogue name or inline source.</summary>
    public string Value { get; }

    /// <summary>Gets the type identifying the resource assembly, or null for other kinds of input.</summary>
    public Type? ResourceOwner { get; }

    /// <summary>Gets whether reconstruction uses a vector input.</summary>
    public bool IsVector { get; }
}

/// <summary>The supported reconstructible inputs for artwork.</summary>
public enum ArtworkOriginKind
{
    /// <summary>Explicit inline SVG source.</summary>
    Svg,

    /// <summary>The name of a bundled Lucide icon.</summary>
    Lucide,

    /// <summary>The absolute path of a file.</summary>
    File,

    /// <summary>The manifest resource name in the assembly identified by the resource owner.</summary>
    Resource,
}
