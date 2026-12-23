namespace SoloUI.Three;

/// <summary>A surface of revolution around Y using radius and height pairs.</summary>
public sealed class LatheGeometry : BufferGeometry
{
    /// <summary>Creates a sweep starting at positive Z.</summary>
    public LatheGeometry(IReadOnlyList<Vector2> points, int segments = 12, double start = 0, double length = Math.Tau)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(segments);
        if (points.Count < 2) { throw new ArgumentException("A profile needs at least two points.", nameof(points)); }
        var b = new Builder();
        int count = points.Count;
        for (int i = 0; i <= segments; i++)
        {
            double u = (double)i / segments;
            var (s, c) = Math.SinCos(start + u * Math.Clamp(length, 0, Math.Tau));
            for (int j = 0; j < count; j++)
            {
                var p = points[j];
                var first = points[Math.Max(0, j - 1)];
                var last = points[Math.Min(count - 1, j + 1)];
                double x = last.Y - first.Y, y = first.X - last.X;
                double norm = Math.Max(1e-30, Math.Sqrt(x * x + y * y));
                b.Vertex(p.X * s, p.Y, p.X * c, s * x / norm, y / norm, c * x / norm, u, (double)j / (count - 1));
                if (i == segments || j == count - 1) { continue; }
                int a = i * count + j;
                b.Face(a, a + count, a + 1);
                b.Face(a + count, a + count + 1, a + 1);
            }
        }
        b.Complete(this);
    }
}

/// <summary>Cylinder or frustum with optional end caps, centered on the Y axis.</summary>
public class CylinderGeometry : BufferGeometry
{
    /// <summary>Builds the side grid and separate cap vertices.</summary>
    public CylinderGeometry(double radiusTop = 1, double radiusBottom = 1, double height = 1,
        int radialSegments = 32, int heightSegments = 1, bool openEnded = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightSegments);
        int n = Math.Max(radialSegments, 3);
        var b = new Builder();
        double slope = (radiusBottom - radiusTop) / height;
        double norm = Math.Sqrt(1 + slope * slope);
        for (int j = 0; j <= heightSegments; j++)
        {
            double v = (double)j / heightSegments, r = MathUtils.Lerp(radiusTop, radiusBottom, v);
            for (int i = 0; i <= n; i++)
            {
                double u = (double)i / n;
                var (s, c) = Math.SinCos(u * Math.Tau);
                b.Vertex(r * s, (.5 - v) * height, r * c, s / norm, slope / norm, c / norm, u, 1 - v);
                if (i == n || j == heightSegments) { continue; }
                int a = j * (n + 1) + i, d = a + n + 1;
                if (j > 0 || radiusTop > 0) { b.Face(a, d, a + 1); }
                if (j < heightSegments - 1 || radiusBottom > 0) { b.Face(d, d + 1, a + 1); }
            }
        }
        if (!openEnded)
        {
            if (radiusTop > 0) { Cap(radiusTop, 1); }
            if (radiusBottom > 0) { Cap(radiusBottom, -1); }
        }
        b.Complete(this);

        void Cap(double radius, int sign)
        {
            double y = height * .5 * sign;
            int first = b.Count;
            for (int i = 0; i < n; i++) { b.Vertex(0, y, 0, 0, sign, 0, .5, .5); }
            for (int i = 0; i <= n; i++)
            {
                var (s, c) = Math.SinCos(Math.Tau * i / n);
                b.Vertex(s * radius, y, c * radius, 0, sign, 0, c * .5 + .5, s * .5 * sign + .5);
                if (i == n) { continue; }
                int a = first + n + i;
                if (sign == 1) { b.Face(a, a + 1, first + i); }
                else { b.Face(a + 1, a, first + i); }
            }
        }
    }
}

/// <summary>A cylinder tapering to a point.</summary>
public sealed class ConeGeometry(double radius = 1, double height = 1, int radialSegments = 32, int heightSegments = 1,
    bool openEnded = false) : CylinderGeometry(0, radius, height, radialSegments, heightSegments, openEnded);

/// <summary>Ellipse in the XY plane.</summary>
public sealed class EllipseCurve(double x = 0, double y = 0, double radiusX = 1, double radiusY = 1)
{
    /// <summary>Samples a complete orbit, including the closing point.</summary>
    public Vector2[] GetPoints(int divisions = 5)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(divisions);
        var points = new Vector2[divisions + 1];
        for (int i = 0; i <= divisions; i++)
        {
            var (s, c) = Math.SinCos(Math.Tau * i / divisions);
            points[i] = new Vector2(x + radiusX * c, y + radiusY * s);
        }
        return points;
    }
}
