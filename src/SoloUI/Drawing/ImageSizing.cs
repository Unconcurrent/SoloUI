namespace SoloUI.Drawing;

/// <summary>Controls how image artwork occupies a logical content box.</summary>
public enum ImageSizing
{
    /// <summary>Preserves the aspect ratio, fits inside the box and centres the result.</summary>
    Fit,
    /// <summary>Preserves the aspect ratio and crops a centred image to cover the box.</summary>
    Fill,
    /// <summary>Stretches each axis independently to fill the box.</summary>
    Stretch,
    /// <summary>Uses one logical unit per source pixel, aligned to the start and clipped.</summary>
    Original,
}
