namespace SoloUI.Drawing;

/// <summary>Chooses how source pixels contribute when an image is resized.</summary>
public enum ImageSampling
{
    /// <summary>Uses bilinear interpolation, averaging areas independently on axes reduced below half size.</summary>
    Default,
    /// <summary>Chooses the nearest pixel centre without interpolation.</summary>
    NearestNeighbor,
    /// <summary>Interpolates the four adjacent premultiplied pixels.</summary>
    Bilinear,
    /// <summary>Averages covered pixel areas on reduced axes and uses bilinear interpolation on enlarged axes.</summary>
    Area,
}
