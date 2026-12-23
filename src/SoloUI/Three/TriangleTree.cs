using Vec4 = System.Numerics.Vector4;
using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Static indexed triangle hierarchy packed into a floating-point texture for GL 4.1 fragment queries.</summary>
/// <remarks>Each branch stores bounds and a forward skip address. A leaf stores triples of position and original vertex index.
/// The hierarchy retains all source triangles. Rebuild after changing the geometry.</remarks>
public sealed class TriangleTree : Texture
{
    /// <summary>Number of texels per row.</summary>
    public const int Width = 1024;

    /// <summary>Number of occupied texels, also the end sentinel for traversal.</summary>
    public int Length { get; }

    /// <summary>Gets a box covering the tree in object coordinates.</summary>
    public BufferGeometry Bounds { get; }

    /// <summary>Builds a depth-first tree over the selected draw range.</summary>
    public TriangleTree(BufferGeometry geometry) : base(TextureTarget.Texture2D)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(geometry);
            var builder = new Builder(geometry);
            Length = builder.Build();
            GL.GetInteger(GetPName.MaxTextureSize, out int max);
            if (Length > Width * max || Length > 1 << 24)
                throw new ArgumentException("Tree exceeds the texture or exact float address space.", nameof(geometry));
            var data = builder.Data;
            var lo = data[0];
            var hi = data[1];
            Bounds = new BoxGeometry(hi.X - lo.X, hi.Y - lo.Y, hi.Z - lo.Z)
                .Translate((lo.X + hi.X) * .5, (lo.Y + hi.Y) * .5, (lo.Z + hi.Z) * .5);
            Bind();
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba32f, Width, (Length + Width - 1) / Width,
                0, PixelFormat.Rgba, PixelType.Float, data);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private readonly record struct Face(Vec4 A, Vec4 B, Vec4 C)
    {
        internal Vec4 Min => Vec4.Min(A, Vec4.Min(B, C));
        internal Vec4 Max => Vec4.Max(A, Vec4.Max(B, C));
        internal float Center(int axis) => (A[axis] + B[axis] + C[axis]) / 3;
    }

    private sealed class Builder
    {
        private readonly Face[] _faces;
        internal Vec4[] Data { get; }
        private int _cursor;

        internal Builder(BufferGeometry geometry)
        {
            var positions = geometry.GetAttribute<float>("position");
            var indices = geometry.Index?.Array;
            int start = geometry.DrawStart;
            int count = Math.Min(geometry.DrawCount, (indices?.Length ?? positions.Count) - start);
            if (positions.ItemSize != 3 || count < 3 || count % 3 != 0)
                throw new ArgumentException("Expected triangles with XYZ positions.", nameof(geometry));
            _faces = new Face[count / 3];
            Data = new Vec4[checked(_faces.Length * 7 + Width)];
            Vec4 Point(int offset)
            {
                int index = indices == null ? offset : checked((int)indices[offset]);
                var p = positions.Vertex(index);
                return new(p[0], p[1], p[2], index);
            }
            for (int i = 0; i < _faces.Length; i++, start += 3)
                _faces[i] = new(Point(start), Point(start + 1), Point(start + 2));
        }

        internal int Build()
        {
            Partition(_faces, 0);
            return _cursor;
        }

        private struct Bin
        {
            private Vec4 _lo, _hi;
            private int _count;

            internal void Include(Vec4 lo, Vec4 hi, int count)
            {
                if (count == 0) return;
                _lo = _count == 0 ? lo : Vec4.Min(_lo, lo);
                _hi = _count == 0 ? hi : Vec4.Max(_hi, hi);
                _count += count;
            }

            internal void Merge(in Bin other) => Include(other._lo, other._hi, other._count);

            internal readonly float Cost
            {
                get
                {
                    var d = _hi - _lo;
                    return _count * (d.X * d.Y + d.Y * d.Z + d.Z * d.X);
                }
            }
        }

        // Minimize expected ray work. Splitting a long, thin surface at its midpoint tends to overlap both children.
        private static (int Axis, float Split) Cut(ReadOnlySpan<Face> faces, Vec4 lo, Vec4 hi)
        {
            const int count = 8;
            Span<Bin> bins = stackalloc Bin[count];
            Span<float> costs = stackalloc float[count];
            int axis = 0;
            float split = lo.X, best = float.PositiveInfinity;
            for (int d = 0; d < 3; d++)
            {
                if (hi[d] <= lo[d]) continue;
                bins.Clear();
                float scale = count / (hi[d] - lo[d]);
                foreach (ref readonly var face in faces)
                {
                    int i = Math.Clamp((int)((face.Center(d) - lo[d]) * scale), 0, count - 1);
                    bins[i].Include(face.Min, face.Max, 1);
                }
                Bin left = default, right = default;
                for (int i = 0; i < count - 1; i++)
                {
                    left.Merge(bins[i]);
                    costs[i] = left.Cost;
                }
                for (int i = count - 1; i > 0; i--)
                {
                    right.Merge(bins[i]);
                    float cost = costs[i - 1] + right.Cost;
                    if (cost >= best || right.Cost == 0 || costs[i - 1] == 0) continue;
                    best = cost;
                    axis = d;
                    split = lo[d] + i / scale;
                }
            }
            return (axis, split);
        }

        private void Partition(Span<Face> faces, int depth)
        {
            var lo = faces[0].Min;
            var hi = faces[0].Max;
            foreach (ref readonly var face in faces[1..])
            {
                lo = Vec4.Min(lo, face.Min);
                hi = Vec4.Max(hi, face.Max);
            }
            int node = _cursor;
            _cursor += 2;
            if (faces.Length <= 4)
            {
                foreach (ref readonly var face in faces)
                {
                    Data[_cursor++] = face.A;
                    Data[_cursor++] = face.B;
                    Data[_cursor++] = face.C;
                }
                hi.W = faces.Length;
            }
            else
            {
                var (axis, split) = Cut(faces, lo, hi);
                int left = 0;
                for (int i = 0; i < faces.Length; i++)
                {
                    if (faces[i].Center(axis) >= split) continue;
                    (faces[i], faces[left]) = (faces[left], faces[i]);
                    left++;
                }
                if (left == 0 || left == faces.Length || depth >= 24) left = faces.Length / 2;
                Partition(faces[..left], depth + 1);
                Partition(faces[left..], depth + 1);
                hi.W = 0;
            }
            lo.W = _cursor;
            Data[node] = lo;
            Data[node + 1] = hi;
        }
    }
}
