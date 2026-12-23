using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>A point and bounding radius. A negative radius denotes an empty sphere.</summary>
public sealed class Sphere(Vector3? center = null, double radius = -1)
{
    /// <summary>Gets the center.</summary>
    public Vector3 Center { get; } = center ?? new();
    /// <summary>Gets or sets the radius.</summary>
    public double Radius { get; set; } = radius;

    /// <summary>Copies the center and radius.</summary>
    public Sphere Set(Vector3 center, double radius)
    {
        Center.Copy(center);
        Radius = radius;
        return this;
    }
}

/// <summary>Plane defined by the dot product with its normal plus a constant.</summary>
public sealed class Plane(Vector3? normal = null, double constant = 0)
{
    /// <summary>Gets the plane normal.</summary>
    public Vector3 Normal { get; } = normal ?? new(1, 0, 0);
    /// <summary>Gets or sets the signed offset.</summary>
    public double Constant { get; set; } = constant;

    /// <summary>Returns signed distance for a unit normal.</summary>
    public double DistanceToPoint(Vector3 point) => Normal.Dot(point) + Constant;
}

/// <summary>Six inward planes extracted from an OpenGL view-projection matrix.</summary>
public sealed class Frustum
{
    private readonly Plane[] _planes = [new(), new(), new(), new(), new(), new()];

    /// <summary>Extracts and normalizes the clip planes.</summary>
    public Frustum SetFromProjectionMatrix(Matrix4 matrix)
    {
        var m = matrix.Value;
        for (int i = 0; i < 6; i++)
        {
            var p = _planes[i];
            int s = i % 2 == 0 ? 1 : -1;
            int j = i / 2;
            p.Normal.Set(m.M14 + s * m[0, j], m.M24 + s * m[1, j], m.M34 + s * m[2, j]);
            double scale = 1 / p.Normal.Length();
            p.Normal.MultiplyScalar(scale);
            p.Constant = (m.M44 + s * m[3, j]) * scale;
        }
        return this;
    }

    /// <summary>Tests whether a sphere lies at least partially inside the volume.</summary>
    public bool IntersectsSphere(Sphere sphere)
    {
        foreach (var p in _planes)
        {
            if (p.DistanceToPoint(sphere.Center) < -sphere.Radius) { return false; }
        }
        return true;
    }
}

/// <summary>Half-line starting at the origin along a unit direction.</summary>
public sealed class Ray(Vector3? origin = null, Vector3? direction = null)
{
    /// <summary>Gets the ray origin.</summary>
    public Vector3 Origin { get; } = origin ?? new();
    /// <summary>Gets the unit direction.</summary>
    public Vector3 Direction { get; } = direction ?? new(0, 0, -1);

    /// <summary>Writes a point at distance t into the supplied destination.</summary>
    public Vector3 At(double t, Vector3 target) => target.Set(Origin.X + t * Direction.X,
        Origin.Y + t * Direction.Y, Origin.Z + t * Direction.Z);

    /// <summary>Returns the forward intersection or null when the plane is missed.</summary>
    public Vector3? IntersectPlane(Plane plane, Vector3 target)
    {
        double d = plane.Normal.Dot(Direction), b = plane.DistanceToPoint(Origin);
        if (d == 0) { return b == 0 ? target.Copy(Origin) : null; }
        double t = -b / d;
        return t < 0 ? null : At(t, target);
    }

    /// <summary>Returns the first forward surface crossing.</summary>
    public Vector3? IntersectSphere(Sphere sphere, Vector3 target)
    {
        if (sphere.Radius < 0) { return null; }
        var oc = sphere.Center.Value - Origin.Value;
        double d = Vector3d.Dot(oc, Direction.Value);
        double h = sphere.Radius * sphere.Radius - oc.LengthSquared + d * d;
        if (h < 0) { return null; }
        double r = Math.Sqrt(h);
        if (d + r < 0) { return null; }
        return At(d < r ? d + r : d - r, target);
    }

    internal double Triangle(Vector3d a, Vector3d b, Vector3d c)
    {
        var edge = b - a;
        var p = Vector3d.Cross(Direction.Value, c - a);
        double det = Vector3d.Dot(edge, p);
        if (Math.Abs(det) < 1e-14) { return -1; }
        var s = Origin.Value - a;
        double u = Vector3d.Dot(s, p) / det;
        if (u is < 0 or > 1) { return -1; }
        var q = Vector3d.Cross(s, edge);
        double v = Vector3d.Dot(Direction.Value, q) / det;
        return v < 0 || u + v > 1 ? -1 : Vector3d.Dot(c - a, q) / det;
    }
}
