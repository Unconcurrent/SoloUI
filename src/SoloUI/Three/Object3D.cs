namespace SoloUI.Three;

/// <summary>A node with parent-relative transforms and an ordered set of children.</summary>
public class Object3D
{
    private readonly List<Object3D> _children = [];

    /// <summary>Runs synchronously before a visible mesh is drawn.</summary>
    public Func<WebGLRenderer, Scene, Camera, ValueTask>? OnBeforeRender { get; set; }

    /// <summary>Creates a detached node with identity transform.</summary>
    public Object3D()
    {
        Rotation.Changed = () => Quaternion.Write(Rotation.ToQuaternion(), false);
        Quaternion.Changed = () => Rotation.Read(Quaternion);
    }

    /// <summary>Gets or sets the application name.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Gets or sets the primary sort order inside the opaque or transparent list.</summary>
    public int RenderOrder { get; set; }
    /// <summary>Gets or sets whether the subtree participates in rendering.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Gets or sets whether the renderer may reject a bounded node outside the camera volume.</summary>
    public bool FrustumCulled { get; set; } = true;

    /// <summary>Gets or sets whether local transforms are automatically composed.</summary>
    public bool MatrixAutoUpdate { get; set; } = true;

    /// <summary>Gets or sets typed application data.</summary>
    public object? UserData { get; set; }

    /// <summary>Removes all children from this node.</summary>
    public Object3D Clear()
    {
        foreach (var child in _children) { child.Parent = null; }
        _children.Clear();
        return this;
    }

    /// <summary>Attaches several children in order.</summary>
    public Object3D Add(params ReadOnlySpan<Object3D> children)
    {
        foreach (var child in children) { Add(child); }
        return this;
    }
    /// <summary>Gets the local position.</summary>
    public Vector3 Position { get; } = new();
    /// <summary>Gets the local scale.</summary>
    public Vector3 Scale { get; } = new(1, 1, 1);
    /// <summary>Gets the local Euler rotation synchronized with Quaternion.</summary>
    public Euler Rotation { get; } = new();
    /// <summary>Gets the local orientation synchronized with Rotation.</summary>
    public Quaternion Quaternion { get; } = new();
    /// <summary>Gets the local transform.</summary>
    public Matrix4 Matrix { get; } = new();
    /// <summary>Gets the world transform.</summary>
    public Matrix4 MatrixWorld { get; } = new();
    /// <summary>Gets the owning node or null at the root.</summary>
    public Object3D? Parent { get; private set; }
    /// <summary>Gets the children in insertion order.</summary>
    public IReadOnlyList<Object3D> Children => _children;

    /// <summary>Reparents a node without changing its local transform.</summary>
    public Object3D Add(Object3D child)
    {
        ArgumentNullException.ThrowIfNull(child);
        for (Object3D? p = this; p is not null; p = p.Parent)
        {
            if (p == child) { throw new ArgumentException("A scene cannot contain a cycle.", nameof(child)); }
        }
        child.RemoveFromParent();
        child.Parent = this;
        _children.Add(child);
        return this;
    }

    /// <summary>Removes a direct child.</summary>
    public Object3D Remove(Object3D child)
    {
        if (_children.Remove(child)) { child.Parent = null; }
        return this;
    }

    /// <summary>Detaches this node.</summary>
    public Object3D RemoveFromParent()
    {
        Parent?.Remove(this);
        return this;
    }

    /// <summary>Visits this object and every descendant in depth-first order.</summary>
    public void Traverse(Action<Object3D> visit)
    {
        visit(this);
        foreach (var child in _children) { child.Traverse(visit); }
    }

    /// <summary>Gets the vertical axis used when aiming at a point.</summary>
    public Vector3 Up { get; } = new(0, 1, 0);

    /// <summary>Reads the world position after refreshing the ancestor chain.</summary>
    public Vector3 GetWorldPosition(Vector3 destination)
    {
        Object3D root = this;
        while (root.Parent is { } parent) { root = parent; }
        root.UpdateMatrixWorld();
        return destination.SetFromMatrixPosition(MatrixWorld);
    }

    /// <summary>Returns the forward direction in world coordinates.</summary>
    public Vector3 GetWorldDirection(Vector3 destination)
    {
        GetWorldPosition(destination);
        var m = MatrixWorld.Value;
        destination.Set(m.M31, m.M32, m.M33).Normalize();
        return this is Camera ? destination.Negate() : destination;
    }

    /// <summary>Aims this node at a world-space point.</summary>
    public void LookAt(Vector3 target)
    {
        var eye = GetWorldPosition(new Vector3());
        var m = new Matrix4();
        if (this is Camera) { m.LookAt(eye, target, Up); }
        else { m.LookAt(target, eye, Up); }
        Quaternion.SetFromRotationMatrix(m);
        if (Parent is { } parent)
        {
            var q = new Quaternion().Write(parent.MatrixWorld.Value.ExtractRotation());
            Quaternion.Premultiply(q.Invert());
        }
    }

    /// <summary>Aims this node at world coordinates.</summary>
    public void LookAt(double x, double y, double z) => LookAt(new Vector3(x, y, z));

    /// <summary>Rebuilds the local transform.</summary>
    public void UpdateMatrix() => Matrix.Compose(Position, Quaternion, Scale);

    /// <summary>Refreshes the subtree from its parent transform.</summary>
    public virtual void UpdateMatrixWorld()
    {
        if (MatrixAutoUpdate) { UpdateMatrix(); }
        if (Parent is null) { MatrixWorld.Copy(Matrix); }
        else { MatrixWorld.MultiplyMatrices(Parent.MatrixWorld, Matrix); }
        foreach (var child in _children) { child.UpdateMatrixWorld(); }
    }
}

/// <summary>Root of a renderable scene.</summary>
public class Scene : Object3D
{
    /// <summary>Gets or sets the single material used for a diagnostic or depth pass.</summary>
    public Material? OverrideMaterial { get; set; }
}

/// <summary>Group for transforming a collection of objects together.</summary>
public class Group : Object3D;
