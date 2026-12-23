namespace SoloUI.Three;

/// <summary>Centered XY rectangle facing positive Z.</summary>
public sealed class PlaneGeometry : BufferGeometry
{
    /// <summary>Creates a plane subdivided into a regular grid.</summary>
    public PlaneGeometry(double width = 1, double height = 1, int widthSegments = 1, int heightSegments = 1)
    {
        var mesh = new Builder();
        Build(mesh, width, height, widthSegments, heightSegments, 0, 1, 2, 1, 1, 0);
        mesh.Complete(this);
    }

    internal static void Build(Builder mesh, double width, double height, int columns, int rows,
        int x, int y, int z, int sx, int sy, double depth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        Span<double> p = stackalloc double[3];
        Span<double> n = stackalloc double[3];
        n.Clear();
        p[z] = depth;
        n[z] = depth < 0 ? -1 : 1;
        int start = mesh.Count;
        for (int j = 0; j <= rows; j++)
        {
            for (int i = 0; i <= columns; i++)
            {
                double u = (double)i / columns, v = 1 - (double)j / rows;
                p[x] = (u - .5) * width * sx;
                p[y] = (v - .5) * height * sy;
                mesh.Vertex(p[0], p[1], p[2], n[0], n[1], n[2], u, v);
                if (j == rows || i == columns) { continue; }
                int a = start + j * (columns + 1) + i, b = a + columns + 1;
                mesh.Face(a, b, a + 1);
                mesh.Face(b, b + 1, a + 1);
            }
        }
    }
}

/// <summary>A centered box with a separate normal and UV grid per face.</summary>
public sealed class BoxGeometry : BufferGeometry
{
    /// <summary>Builds the positive and negative X, Y and Z faces in sequence.</summary>
    public BoxGeometry(double width = 1, double height = 1, double depth = 1)
    {
        var b = new Builder();
        PlaneGeometry.Build(b, depth, height, 1, 1, 2, 1, 0, -1, 1, depth: width / 2);
        PlaneGeometry.Build(b, depth, height, 1, 1, 2, 1, 0, 1, 1, -width / 2);
        PlaneGeometry.Build(b, width, depth, 1, 1, 0, 2, 1, 1, -1, height / 2);
        PlaneGeometry.Build(b, width, depth, 1, 1, 0, 2, 1, 1, 1, -height / 2);
        PlaneGeometry.Build(b, width, height, 1, 1, 0, 1, 2, 1, 1, depth / 2);
        PlaneGeometry.Build(b, width, height, 1, 1, 0, 1, 2, -1, 1, -depth / 2);
        b.Complete(this);
    }
}

/// <summary>UV sphere around the local Y axis.</summary>
public sealed class SphereGeometry : BufferGeometry
{
    /// <summary>Builds a sphere with duplicated seam and pole vertices.</summary>
    public SphereGeometry(double radius = 1, int widthSegments = 32, int heightSegments = 16)
    {
        int w = Math.Max(3, widthSegments), h = Math.Max(2, heightSegments);
        var b = new Builder();
        for (int j = 0; j <= h; j++)
        {
            double v = (double)j / h, t = v * Math.PI;
            double du = j == 0 ? .5 / w : j == h ? -.5 / w : 0;
            for (int i = 0; i <= w; i++)
            {
                double u = (double)i / w, p = u * Math.Tau;
                double x = -Math.Cos(p) * Math.Sin(t), y = Math.Cos(t), z = Math.Sin(p) * Math.Sin(t);
                b.Vertex(radius * x, radius * y, radius * z, x, y, z, u + du, 1 - v);
                if (i == w || j == h) { continue; }
                int a = j * (w + 1) + i, c = a + w + 1;
                if (j != 0) { b.Face(a + 1, a, c + 1); }
                if (j != h - 1) { b.Face(a, c, c + 1); }
            }
        }
        b.Complete(this);
    }
}

/// <summary>Annular strip in the XY plane.</summary>
public sealed class RingGeometry : BufferGeometry
{
    /// <summary>Builds a flat ring facing positive Z.</summary>
    public RingGeometry(double innerRadius = .5, double outerRadius = 1, int segments = 32)
    {
        int n = Math.Max(3, segments);
        var b = new Builder();
        for (int j = 0; j <= 1; j++)
        {
            double radius = j == 0 ? innerRadius : outerRadius;
            for (int i = 0; i <= n; i++)
            {
                double a = i * Math.Tau / n;
                double x = Math.Cos(a) * radius, y = Math.Sin(a) * radius;
                b.Vertex(x, y, 0, 0, 0, 1, .5 + .5 * x / outerRadius, .5 + .5 * y / outerRadius);
                if (j == 0 && i < n)
                {
                    b.Face(i, i + n + 1, i + 1);
                    b.Face(i + n + 1, i + n + 2, i + 1);
                }
            }
        }
        b.Complete(this);
    }
}
