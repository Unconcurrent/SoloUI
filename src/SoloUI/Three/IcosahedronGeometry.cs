using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>Subdivided icosahedron with consecutive, unindexed triangle corners.</summary>
public sealed class IcosahedronGeometry : BufferGeometry
{
    /// <summary>Splits each of the twenty faces into (detail + 1) squared triangles.</summary>
    public IcosahedronGeometry(double radius = 1, int detail = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(detail);
        double t = (1 + Math.Sqrt(5)) / 2;
        Vector3d[] vertices =
        [
            new(-1,t,0), new(1,t,0), new(-1,-t,0), new(1,-t,0),
            new(0,-1,t), new(0,1,t), new(0,-1,-t), new(0,1,-t),
            new(t,0,-1), new(t,0,1), new(-t,0,-1), new(-t,0,1)
        ];
        ReadOnlySpan<int> faces =
        [
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        ];
        int n = checked(detail + 1);
        var mesh = new Builder();
        for (int i = 0; i < faces.Length; i += 3)
        {
            var a = vertices[faces[i]];
            var b = vertices[faces[i + 1]];
            var c = vertices[faces[i + 2]];
            for (int row = 0; row < n; row++)
            {
                for (int col = 0; col < n - row; col++)
                {
                    Face(At(row, col + 1), At(row + 1, col), At(row, col));
                    if (col + 1 < n - row) { Face(At(row, col + 1), At(row + 1, col + 1), At(row + 1, col)); }
                }
            }

            Vector3d At(int row, int column) => (a * (n - row - column) + b * column + c * row).Normalized();
        }
        mesh.Complete(this);

        void Face(Vector3d a, Vector3d b, Vector3d c)
        {
            var normal = Vector3d.Cross(b - a, c - a).Normalized();
            Corner(a);
            Corner(b);
            Corner(c);
            void Corner(Vector3d v)
            {
                var p = v * radius;
                var d = detail == 0 ? normal : v;
                mesh.Vertex(p.X, p.Y, p.Z, d.X, d.Y, d.Z, .5 + Math.Atan2(v.Z, -v.X) / Math.Tau, .5 + Math.Asin(v.Y) / Math.PI);
            }
        }
    }
}
