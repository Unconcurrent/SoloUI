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

    /// <summary>Assigns a packed sRGB value.</summary>
    public Color Set(int hex) => SetHex(hex);

    /// <summary>Converts a hue in turns and normalized saturation and lightness to working RGB.</summary>
    public Color SetHSL(double h, double s, double l)
    {
        h -= Math.Floor(h);
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        double high = l <= .5 ? l * (1 + s) : l + s - l * s;
        double low = 2 * l - high;
        double Channel(double t)
        {
            t -= Math.Floor(t);
            if (t < 1.0 / 6) return low + (high - low) * 6 * t;
            if (t < .5) return high;
            return t < 2.0 / 3 ? low + (high - low) * (2.0 / 3 - t) * 6 : low;
        }
        return SetRGB(Channel(h + 1.0 / 3), Channel(h), Channel(h - 1.0 / 3));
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

    /// <summary>Converts linear color to a packed sRGB integer.</summary>
    public int GetHex()
    {
        static int Encode(double v)
        {
            v = Math.Clamp(v, 0, 1);
            double encoded = v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055;
            return (int)Math.Floor(255 * encoded + .5);
        }
        return (Encode(R) << 16) | (Encode(G) << 8) | Encode(B);
    }

    /// <summary>Interpolates in linear working space.</summary>
    public Color Lerp(Color target, double t) => SetRGB(R + (target.R - R) * t, G + (target.G - G) * t, B + (target.B - B) * t);

    /// <summary>Returns the linear RGB components.</summary>
    public double[] ToArray() => [R, G, B];
}
