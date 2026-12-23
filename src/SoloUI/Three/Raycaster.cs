using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>World-space intersection, optionally identifying a particular instance.</summary>
public sealed record Intersection(double Distance, Vector3 Point, Object3D Target, int? InstanceId, int FaceIndex);

/// <summary>View-space picking against indexed or unindexed triangle meshes.</summary>
public sealed class Raycaster
{
    /// <summary>Gets the current world-space ray.</summary>
    public Ray Ray { get; } = new();
    /// <summary>Gets or sets the minimum accepted distance.</summary>
    public double Near { get; set; }
    /// <summary>Gets or sets the maximum accepted distance.</summary>
    public double Far { get; set; } = double.PositiveInfinity;

    /// <summary>Constructs a ray through normalized device coordinates.</summary>
    public void SetFromCamera(Vector2 coordinates, Camera camera)
    {
        if (camera is OrthographicCamera lens)
        {
            Ray.Origin.Set(coordinates.X, coordinates.Y, (lens.Near + lens.Far) / (lens.Near - lens.Far)).Unproject(camera);
            camera.GetWorldDirection(Ray.Direction);
        }
        else
        {
            Ray.Origin.SetFromMatrixPosition(camera.MatrixWorld);
            Ray.Direction.Set(coordinates.X, coordinates.Y, .5).Unproject(camera).Sub(Ray.Origin).Normalize();
        }
    }

    /// <summary>Returns nearest-first hits for a single node or subtree.</summary>
    public List<Intersection> IntersectObject(Object3D obj, bool recursive = true) => IntersectObjects([obj], recursive);

    /// <summary>Intersects all visible objects, retaining the original instance IDs.</summary>
    public List<Intersection> IntersectObjects(IEnumerable<Object3D> objects, bool recursive = true)
    {
        List<Intersection> hits = [];
        foreach (var obj in objects) { Visit(obj); }
        hits.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        return hits;

        void Visit(Object3D obj)
        {
            if (!obj.Visible) { return; }
            if (obj is IMesh mesh)
            {
                if (obj is IInstances instances)
                {
                    for (int i = 0; i < instances.Count; i++)
                        Test(obj, mesh.Geometry, instances.Transform(i) * obj.MatrixWorld.Value, i, hits);
                }
                else { Test(obj, mesh.Geometry, obj.MatrixWorld.Value, null, hits); }
            }
            if (recursive) { foreach (var child in obj.Children) { Visit(child); } }
        }
    }

    private void Test(Object3D owner, BufferGeometry geometry, Matrix4d matrix, int? id, List<Intersection> hits)
    {
        if (matrix.Determinant == 0) { return; }
        var inverse = Matrix4d.Invert(matrix);
        var local = new Ray();
        var origin = Vector3d.TransformPosition(Ray.Origin.Value, inverse);
        var direction = Vector3d.TransformVector(Ray.Direction.Value, inverse);
        local.Origin.Set(origin.X, origin.Y, origin.Z);
        local.Direction.Set(direction.X, direction.Y, direction.Z).Normalize();
        if (geometry.BoundingSphere is null) { geometry.ComputeBoundingSphere(); }
        if (local.IntersectSphere(geometry.BoundingSphere ?? throw new InvalidOperationException(), new()) is null) { return; }
        var points = geometry.GetAttribute<float>("position");
        var index = geometry.Index?.Array;
        int count = index?.Length ?? points.Count;
        int end = Math.Min(count - geometry.DrawStart, geometry.DrawCount) + geometry.DrawStart;
        for (int i = geometry.DrawStart; i + 2 < end; i += 3)
        {
            double t = local.Triangle(Read(i), Read(i + 1), Read(i + 2));
            if (t < 0) { continue; }
            double distance = t / direction.Length;
            if (distance >= Near && distance <= Far) { hits.Add(new(distance, Ray.At(distance, new()), owner, id, i / 3)); }
        }

        Vector3d Read(int offset)
        {
            var v = points.Vertex(index is null ? offset : (int)index[offset]);
            return new(v[0], v[1], v[2]);
        }
    }
}
