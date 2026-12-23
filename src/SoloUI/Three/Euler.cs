using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>Intrinsic rotations in radians, using the supplied axis order.</summary>
public sealed class Euler(double x = 0, double y = 0, double z = 0, string order = "XYZ")
{
    private double _x = x;
    private double _y = y;
    private double _z = z;
    internal Action? Changed { get; set; }

    /// <summary>Gets or sets the X angle.</summary>
    public double X { get => _x; set => Set(value, Y, Z); }
    /// <summary>Gets or sets the Y angle.</summary>
    public double Y { get => _y; set => Set(X, value, Z); }
    /// <summary>Gets or sets the Z angle.</summary>
    public double Z { get => _z; set => Set(X, Y, value); }
    /// <summary>Gets the order in which axes are combined.</summary>
    public string Order { get; private set; } = Validate(order);

    private static string Validate(string value) => value is "XYZ" or "YXZ" or "ZXY" or "ZYX" or "YZX" or "XZY"
        ? value : throw new ArgumentOutOfRangeException(nameof(value));

    /// <summary>Sets the angles and optionally changes axis order.</summary>
    public Euler Set(double x, double y, double z, string? order = null)
    {
        if (order is not null) { Order = Validate(order); }
        (_x, _y, _z) = (x, y, z);
        Changed?.Invoke();
        return this;
    }

    /// <summary>Copies all angles and the order.</summary>
    public Euler Copy(Euler e) => Set(e.X, e.Y, e.Z, e.Order);

    /// <summary>Returns an independent copy.</summary>
    public Euler Clone() => new(X, Y, Z, Order);

    internal Quaterniond ToQuaternion()
    {
        var result = Quaterniond.Identity;
        foreach (char axis in Order)
        {
            result *= axis switch
            {
                'X' => Quaterniond.FromAxisAngle(Vector3d.UnitX, X),
                'Y' => Quaterniond.FromAxisAngle(Vector3d.UnitY, Y),
                _ => Quaterniond.FromAxisAngle(Vector3d.UnitZ, Z)
            };
        }
        return result;
    }

    internal void Read(Quaternion q)
    {
        var m = Matrix4d.CreateFromQuaternion(q.Value);
        int i = Order[0] - 'X', j = Order[1] - 'X', k = Order[2] - 'X';
        int sign = (i + 1) % 3 == j ? 1 : -1;
        Span<double> angles = stackalloc double[3];
        double sine = sign * m[k, i];
        angles[j] = Math.Asin(Math.Clamp(sine, -1, 1));
        bool singular = Math.Abs(sine) >= 0.9999999;
        angles[i] = singular ? Math.Atan2(sign * m[j, k], m[j, j]) : Math.Atan2(-sign * m[k, j], m[k, k]);
        angles[k] = singular ? 0 : Math.Atan2(-sign * m[j, i], m[i, i]);
        (_x, _y, _z) = (angles[0], angles[1], angles[2]);
    }
}
