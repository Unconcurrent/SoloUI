namespace StbImageSharp;

internal sealed class ImageResult
{
    public int Width { get; init; }
    public int Height { get; init; }
    public ColorComponents SourceComp { get; init; }
    public ColorComponents Comp { get; set; }
    public byte[] Data { get; set; } = [];
}
