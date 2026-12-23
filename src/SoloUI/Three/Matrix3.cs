using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>Linear three-dimensional transform, used for rotations and normals.</summary>
public sealed class Matrix3
{
    internal Matrix3d Value { get; private set; } = Matrix3d.Identity;

    /// <summary>Reads the linear part of an affine matrix.</summary>
    public Matrix3 SetFromMatrix4(Matrix4 m)
    {
        Value = new(m.Value.Row0.Xyz, m.Value.Row1.Xyz, m.Value.Row2.Xyz);
        return this;
    }

    /// <summary>Transposes in place.</summary>
    public Matrix3 Transpose()
    {
        Value = Matrix3d.Transpose(Value);
        return this;
    }

    /// <summary>Copies all elements.</summary>
    public Matrix3 Copy(Matrix3 source)
    {
        Value = source.Value;
        return this;
    }
}

/// <summary>Three angle and interpolation helpers.</summary>
public static class MathUtils
{
    /// <summary>Converts degrees to radians.</summary>
    public static double DegToRad(double degrees) => degrees * Math.PI / 180;

    /// <summary>Clamps a value into the interval.</summary>
    public static double Clamp(double x, double min, double max) => Math.Max(min, Math.Min(max, x));

    /// <summary>Interpolates between endpoints.</summary>
    public static double Lerp(double x, double y, double t) => (1 - t) * x + t * y;

    /// <summary>Interpolates with zero slope at the interval endpoints.</summary>
    public static double Smoothstep(double x, double min, double max)
    {
        if (x <= min) { return 0; }
        if (x >= max) { return 1; }
        double t = (x - min) / (max - min);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>Working color space for linear material inputs.</summary>
public static class ColorManagement
{
    /// <summary>Gets the Three color space name for linear sRGB.</summary>
    public static string WorkingColorSpace => "srgb-linear";
}
