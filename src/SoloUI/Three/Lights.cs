namespace SoloUI.Three;

/// <summary>Scene light with linear color and an intensity multiplier.</summary>
public abstract class Light : Object3D
{
    /// <summary>Creates a light at the local origin.</summary>
    protected Light(int color, double intensity) => (Color, Intensity) = (new(color), intensity);

    /// <summary>Gets or sets the light color.</summary>
    public Color Color { get; set; }
    /// <summary>Gets or sets the intensity multiplier.</summary>
    public double Intensity { get; set; }
}

/// <summary>Uniform illumination.</summary>
public sealed class AmbientLight(int color = 0xffffff, double intensity = 1) : Light(color, intensity);

/// <summary>Parallel illumination aimed at a target node.</summary>
public sealed class DirectionalLight : Light
{
    /// <summary>Creates a light directed down the Y axis.</summary>
    public DirectionalLight(int color = 0xffffff, double intensity = 1) : base(color, intensity) => Position.Y = 1;
    /// <summary>Gets or sets the target of this light.</summary>
    public Object3D Target { get; set; } = new();
    /// <summary>Gets or sets whether this directional light casts shadows.</summary>
    public bool CastShadow { get; set; }
    /// <summary>Gets the orthographic projection and shadow map parameters.</summary>
    public DirectionalLightShadow Shadow { get; } = new();
}

/// <summary>Illuminates from a point with distance falloff.</summary>
public sealed class PointLight(int color = 0xffffff, double intensity = 1, double distance = 0, double decay = 2)
    : Light(color, intensity)
{
    /// <summary>Gets or sets the cutoff radius or zero for unlimited range.</summary>
    public double Distance { get; set; } = distance;
    /// <summary>Gets or sets the exponent of the distance falloff.</summary>
    public double Decay { get; set; } = decay;
}

/// <summary>Interpolates between ground and sky illumination.</summary>
public sealed class HemisphereLight : Light
{
    /// <summary>Creates a light with sky above the Y plane.</summary>
    public HemisphereLight(int skyColor = 0xffffff, int groundColor = 0xffffff, double intensity = 1)
        : base(skyColor, intensity)
    {
        GroundColor = new(groundColor);
        Position.Y = 1;
    }

    /// <summary>Gets or sets the ground color.</summary>
    public Color GroundColor { get; set; }
}
