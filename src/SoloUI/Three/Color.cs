namespace SoloUI.Three;

/// <summary>Linear RGB color. Packed hexadecimal input is encoded sRGB.</summary>
public sealed class Color(double r, double g, double b)
{
    /// <summary>Creates a white color.</summary>
    public Color() : this(1, 1, 1) { }

    /// <summary>Creates a linear color from a packed hexadecimal RGB value.</summary>
    public Color(int hex) : this() => SetHex(hex);

    /// <summary>Gets or sets linear red.</summary>
    public double R { get; set; } = r;
    /// <summary>Gets or sets linear green.</summary>
    public double G { get; set; } = g;
    /// <summary>Gets or sets linear blue.</summary>
    public double B { get; set; } = b;

    /// <summary>Converts hexadecimal RGB material options.</summary>
    public static implicit operator Color(int value) => new(value);

    /// <summary>Sets all channels in working color space.</summary>
    public Color SetRGB(double r, double g, double b)
    {
        (R, G, B) = (r, g, b);
        return this;
    }

    /// <summary>Decodes a packed RGB value.</summary>
    public Color SetHex(int hex) => SetRGB(Linear(hex >> 16), Linear(hex >> 8), Linear(hex));

    private static double Linear(int channel)
    {
        double v = (channel & 255) / 255.0;
        return v < 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    /// <summary>Scales all channels without clamping.</summary>
    public Color MultiplyScalar(double scale) => SetRGB(R * scale, G * scale, B * scale);

    /// <summary>Copies the linear components.</summary>
    public Color Copy(Color other) => SetRGB(other.R, other.G, other.B);

    /// <summary>Returns an independent color.</summary>
    public Color Clone() => new(R, G, B);
}
