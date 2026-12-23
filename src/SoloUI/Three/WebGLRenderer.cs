using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Renders Three scene graphs on the current desktop GL context.</summary>
public partial class WebGLRenderer : IDisposable
{
    private readonly Frustum _frustum = new();
    private readonly Sphere _bounds = new();
    private readonly Dictionary<(string Vertex, string Fragment), ShaderProgram> _variants = [];
    private readonly ShaderProgram _standard = new(_vertex, _fragment);
    private readonly Dictionary<string, ShaderProgram> _surfaces = new(StringComparer.Ordinal);
    private ShaderProgram _shader => _surface ?? _standard;
    private ShaderProgram? _surface;
    private readonly Dictionary<BufferGeometry, GeometryBatch> _buffers = [];
    private readonly InstancedMesh<BufferGeometry, Material> _single = new(new(), new(), 1);
    private readonly Matrix4 _vp = new();
    private readonly float[] _matrix = new float[16];
    private readonly List<Object3D> _opaque = [], _transparent = [], _casters = [];
    private readonly List<Light> _lights = [];
    private readonly Vector3 _eye = new(), _position = new(), _direction = new();
    private bool _disposed;

    /// <summary>Renders visible meshes into the current viewport, drawing transparent surfaces last.</summary>
    public void Render(Scene scene, Camera camera)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (AutoClear) Clear();
        GL.GetInteger(GetPName.Viewport, _viewport);
        scene.UpdateMatrixWorld();
        camera.UpdateMatrixWorld();
        _vp.MultiplyMatrices(camera.ProjectionMatrix, camera.MatrixWorldInverse);
        _eye.SetFromMatrixPosition(camera.MatrixWorld);
        _casters.Clear();
        _opaque.Clear();
        _transparent.Clear();
        _lights.Clear();
        _frustum.SetFromProjectionMatrix(_vp);
        Collect(scene);
        UpdateShadow();
        _opaque.Sort(static (a, b) => a.RenderOrder.CompareTo(b.RenderOrder));
        _transparent.Sort(CompareDepth);
        SelectSurface(null, camera, true);
        GL.Enable(EnableCap.DepthTest);
        GL.DepthFunc(DepthFunction.Lequal);
        GL.Disable(EnableCap.Blend);
        foreach (var node in _opaque) { Draw(node, scene, camera); }
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        foreach (var node in _transparent) { Draw(node, scene, camera); }
        GL.Disable(EnableCap.CullFace);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.DepthTest);
        GL.UseProgram(0);
    }

    private int CompareDepth(Object3D a, Object3D b)
    {
        if (a.RenderOrder != b.RenderOrder) { return a.RenderOrder.CompareTo(b.RenderOrder); }
        double x = _position.SetFromMatrixPosition(a.MatrixWorld).DistanceToSquared(_eye);
        return _position.SetFromMatrixPosition(b.MatrixWorld).DistanceToSquared(_eye).CompareTo(x);
    }

    private void Collect(Object3D node)
    {
        if (!node.Visible) { return; }
        if (node is Light light) { _lights.Add(light); }
        if (node is IMesh { CastShadow: true } caster && caster.Material.Visible && caster.Geometry.HasAttribute("position"))
            _casters.Add(node);
        if (node is IMesh mesh && mesh.Material.Visible && InView(node, mesh.Geometry))
        {
            (mesh.Material.Transparent ? _transparent : _opaque).Add(node);
        }
        for (int i = 0; i < node.Children.Count; i++) { Collect(node.Children[i]); }
    }

    private bool InView(Object3D node, BufferGeometry geometry)
    {
        if (!node.FrustumCulled || node is IInstances || geometry.BoundingSphere is not { } sphere) return true;
        var m = node.MatrixWorld.Value;
        double scale = Math.Max(m.Row0.Xyz.Length, Math.Max(m.Row1.Xyz.Length, m.Row2.Xyz.Length));
        _bounds.Center.Copy(sphere.Center).ApplyMatrix4(node.MatrixWorld);
        _bounds.Radius = sphere.Radius * scale;
        return _frustum.IntersectsSphere(_bounds);
    }

    private GeometryBatch BufferFor(BufferGeometry geometry)
    {
        if (!_buffers.TryGetValue(geometry, out var buffer))
        {
            buffer = new GeometryBatch(geometry);
            _buffers.Add(geometry, buffer);
        }
        return buffer;
    }

    private void Draw(Object3D node, Scene scene, Camera camera)
    {
        if (node.OnBeforeRender is { } callback) { SynchronousEvent.Consume(callback(this, scene, camera)); }
        if (node is LineSegments2 line) { DrawSegments(line); return; }
        var mesh = (IMesh)node;
        if (!mesh.Geometry.Attributes.ContainsKey("position")) return;
        var buffer = BufferFor(mesh.Geometry);
        var material = scene.OverrideMaterial ?? mesh.Material;
        Configure(material);
        if (material is ShaderMaterial custom)
        {
            BindCustom(custom, node);
        }
        else
        {
            SelectSurface(material as MeshStandardNodeMaterial, camera, false);
            BindStandard(material, node);
            BindSurface(material, node, mesh.Geometry, camera);
        }
        var topology = node switch { Points => PrimitiveType.Points, Line => PrimitiveType.LineStrip, _ => PrimitiveType.Triangles };
        if (node is Points) GL.Enable(EnableCap.ProgramPointSize);
        buffer.Submit(node as IInstances ?? _single, topology);
        if (node is Points) GL.Disable(EnableCap.ProgramPointSize);
    }

    private void BindCustom(ShaderMaterial material, Object3D node)
    {
        var key = (material.VertexShader, material.FragmentShader);
        if (!_variants.TryGetValue(key, out var program))
        {
            program = new ShaderProgram(key.VertexShader, key.FragmentShader);
            _variants.Add(key, program);
        }
        program.Use();
        node.MatrixWorld.ToArray(_matrix);
        GL.UniformMatrix4(program.Location("modelMatrix"), 1, false, _matrix);
        _vp.ToArray(_matrix);
        GL.UniformMatrix4(program.Location("viewProjection"), 1, false, _matrix);
        GL.Uniform3(program.Location("cameraPosition"), (float)_eye.X, (float)_eye.Y, (float)_eye.Z);
        int inverse = program.Location("modelWorldMatrixInverse");
        if (inverse >= 0)
        {
            _mvp.Copy(node.MatrixWorld).Invert().ToArray(_matrix);
            GL.UniformMatrix4(inverse, 1, false, _matrix);
        }
        material.Apply(program);
    }

    private static void Configure(Material material)
    {
        if (material.DepthTest) { GL.Enable(EnableCap.DepthTest); }
        else { GL.Disable(EnableCap.DepthTest); }
        GL.DepthMask(material.DepthWrite);
        if (material.Side == Side.DoubleSide) { GL.Disable(EnableCap.CullFace); }
        else
        {
            GL.Enable(EnableCap.CullFace);
            GL.CullFace(material.Side == Side.Back ? TriangleFace.Front : TriangleFace.Back);
        }
        if (material.Blending == Blending.None || (!material.Transparent && material.Blending == Blending.Normal))
        {
            GL.Disable(EnableCap.Blend);
            return;
        }
        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        if (material.Blending == Blending.Custom) { GL.BlendFunc(material.BlendSrc, material.BlendDst); }
        else
        {
            GL.BlendFunc(BlendingFactor.SrcAlpha,
                material.Blending == Blending.Additive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha);
        }
    }

    private void SelectSurface(MeshStandardNodeMaterial? material, Camera camera, bool refresh)
    {
        ShaderProgram? variant = null;
        if (material is { SurfaceShader.Length: > 0 })
        {
            var body = material.SurfaceShader;
            if (!_surfaces.TryGetValue(body, out variant))
            {
                variant = new ShaderProgram(_vertex, _fragment.Replace("// SURFACE", body, StringComparison.Ordinal));
                _surfaces.Add(body, variant);
            }
        }
        if (!refresh && variant == _surface) return;
        _surface = variant;
        _shader.Use();
        Matrix("vp", _vp);
        Matrix("view", camera.MatrixWorldInverse);
        Vector("eye", _eye);
        BindLights();
        BindShadow();
    }

    private void BindStandard(Material material, Object3D node)
    {
        _shader.Use();
        Matrix("world", node.MatrixWorld);
        Rgb("albedo", material.Color, 1);
        GL.Uniform1(_shader.Location("opacity"), (float)material.Opacity);
        GL.Uniform1(_shader.Location("lit"), material is MeshStandardMaterial ? 1 : 0);
        if (material is MeshStandardMaterial standard)
        {
            Rgb("emission", standard.Emissive, standard.EmissiveIntensity);
            GL.Uniform1(_shader.Location("metalness"), (float)standard.Metalness);
            GL.Uniform1(_shader.Location("roughness"), (float)standard.Roughness);
        }

    }

    private void BindLights()
    {
        int count = 0;
        _direction.SetScalar(0);
        GL.Uniform3(_shader.Location("sky"), 0f, 0f, 0f);
        GL.Uniform3(_shader.Location("ground"), 0f, 0f, 0f);
        foreach (var light in _lights)
        {
            var c = light.Color;
            double power = light.Intensity;
            _position.SetFromMatrixPosition(light.MatrixWorld);
            if (light is AmbientLight)
            {
                _direction.Set(_direction.X + c.R * power, _direction.Y + c.G * power, _direction.Z + c.B * power);
                continue;
            }
            if (light is HemisphereLight hemi)
            {
                Vector("pole", _position.Normalize());
                Rgb("ground", hemi.GroundColor, power);
                Rgb("sky", c, power);
                continue;
            }
            if (count == 8) { throw new NotSupportedException("At most eight direct lights are supported."); }
            if (light is DirectionalLight beam)
            {
                var target = beam.Target.MatrixWorld.Value.Row3;
                _position.Set(_position.X - target.X, _position.Y - target.Y, _position.Z - target.Z).Normalize();
            }
            var point = light as PointLight;
            GL.Uniform4(_shader.Location($"lights[{count}]"), (float)_position.X, (float)_position.Y, (float)_position.Z,
                point is null ? 0f : 1f);
            GL.Uniform4(_shader.Location($"colors[{count}]"), (float)(c.R * power), (float)(c.G * power),
                (float)(c.B * power), (float)(point?.Distance ?? 0));
            GL.Uniform1(_shader.Location($"decay[{count}]"), (float)(point?.Decay ?? 0));
            count++;
        }
        Vector("ambient", _direction);
        GL.Uniform1(_shader.Location("count"), count);
    }

    private void Matrix(string name, Matrix4 matrix)
    {
        matrix.ToArray(_matrix);
        GL.UniformMatrix4(_shader.Location(name), 1, false, _matrix);
    }

    private void Vector(string name, Vector3 v) => GL.Uniform3(_shader.Location(name), (float)v.X, (float)v.Y, (float)v.Z);

    private void Rgb(string name, Color c, double k) =>
        GL.Uniform3(_shader.Location(name), (float)(c.R * k), (float)(c.G * k), (float)(c.B * k));

    /// <summary>Releases the cached GPU data without changing any mesh holding this geometry.</summary>
    public void Release(BufferGeometry geometry)
    {
        if (geometry is LineSegmentsGeometry lines && _segments.Remove(lines, out var entry)) entry.Batch.Dispose();
        if (_buffers.Remove(geometry, out var batch)) { batch.Dispose(); }
    }

    /// <summary>Releases all graphics resources on the current context.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        foreach (var batch in _buffers.Values) { batch.Dispose(); }
        _buffers.Clear();
        foreach (var program in _variants.Values) { program.Dispose(); }
        _variants.Clear();
        if (_target is not null) SetRenderTarget(null);
        foreach (var entry in _segments.Values) { entry.Batch.Dispose(); }
        _segments.Clear();
        _depth?.Dispose();
        _shadow?.Dispose();
        _wide?.Dispose();
        foreach (var program in _surfaces.Values) { program.Dispose(); }
        _surfaces.Clear();
        _standard.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
