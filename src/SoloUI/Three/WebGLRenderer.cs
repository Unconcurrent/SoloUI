using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Renders Three scene graphs on the current desktop GL context.</summary>
public sealed class WebGLRenderer : IDisposable
{
    private const string _vertex = """
        #version 410 core
        layout(location=0) in vec3 position;
        layout(location=3) in mat4 instance;
        layout(location=7) in vec3 instanceColor;
        uniform mat4 vp, world;
        out vec3 p, tint;
        void main(){
            p=(world*instance*vec4(position,1.)).xyz;
            tint=instanceColor;
            gl_Position=vp*vec4(p,1.);
        }
        """;
    private const string _fragment = """
        #version 410 core
        in vec3 p,tint;
        out vec4 result;
        uniform vec3 eye,albedo,emission,ambient,ground,sky,pole;
        uniform float opacity,roughness,metalness;
        uniform bool lit;
        uniform int count;
        uniform vec4 lights[8],colors[8];
        uniform float decay[8];
        void main(){
            vec3 base=albedo*tint;
            vec3 n=normalize(cross(dFdx(p),dFdy(p)));
            vec3 v=normalize(eye-p);
            vec3 c=lit?emission+base*(ambient+mix(ground,sky,.5+.5*dot(n,pole))):base;
            for(int i=0;lit && i<count;i++){
                bool point=lights[i].w>0.;
                vec3 d=point?lights[i].xyz-p:lights[i].xyz;
                float dist=max(.0001,length(d));
                vec3 l=d/dist,h=normalize(v+l);
                float att=point?1./max(.01,pow(dist,decay[i])):1.;
                float limit=colors[i].w;
                if(limit>0.) att*=pow(max(0.,1.-pow(dist/limit,4.)),2.);
                float nv=max(.001,dot(n,v)),nl=max(.0,dot(n,l)),nh=max(.0,dot(n,h));
                float a2=pow(max(.06,roughness),4.), k=pow(roughness+1.,2.)/8.;
                float denom=1.+nh*nh*(a2-1.);
                vec3 f0=mix(vec3(.04),base,metalness);
                vec3 f=f0+(1.-f0)*pow(1.-clamp(dot(v,h),0.,1.),5.);
                vec3 spec=f*a2/(12.56637*denom*denom*mix(nl,1.,k)*mix(nv,1.,k));
                c+=colors[i].rgb*att*nl*(base*(1.-metalness)/3.14159+spec);
            }
            c=max(vec3(0.),c);
            result=vec4(mix(12.92*c,1.055*pow(c,vec3(1./2.4))-.055,step(.0031308,c)),opacity);
        }
        """;

    private readonly Dictionary<(string Vertex, string Fragment), ShaderProgram> _variants = [];
    private readonly ShaderProgram _shader = new(_vertex, _fragment);
    private readonly Dictionary<BufferGeometry, GeometryBatch> _buffers = [];
    private readonly InstancedMesh<BufferGeometry, Material> _single = new(new(), new(), 1);
    private readonly Matrix4 _vp = new();
    private readonly float[] _matrix = new float[16];
    private readonly List<Object3D> _opaque = [], _transparent = [];
    private readonly List<Light> _lights = [];
    private readonly Vector3 _eye = new(), _position = new(), _direction = new();
    private bool _disposed;

    /// <summary>Renders visible meshes into the current viewport, drawing transparent surfaces last.</summary>
    public void Render(Scene scene, Camera camera)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        scene.UpdateMatrixWorld();
        camera.UpdateMatrixWorld();
        _vp.MultiplyMatrices(camera.ProjectionMatrix, camera.MatrixWorldInverse);
        _eye.SetFromMatrixPosition(camera.MatrixWorld);
        _opaque.Clear();
        _transparent.Clear();
        _lights.Clear();
        Collect(scene);
        _opaque.Sort(static (a, b) => a.RenderOrder.CompareTo(b.RenderOrder));
        _transparent.Sort(CompareDepth);
        _shader.Use();
        Matrix("vp", _vp);
        Vector("eye", _eye);
        BindLights();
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
        if (node is IMesh mesh) { (mesh.Material.Transparent ? _transparent : _opaque).Add(node); }
        for (int i = 0; i < node.Children.Count; i++) { Collect(node.Children[i]); }
    }

    private void Draw(Object3D node, Scene scene, Camera camera)
    {
        if (node.OnBeforeRender is { } callback) { SynchronousEvent.Consume(callback(this, scene, camera)); }
        var mesh = (IMesh)node;
        if (!_buffers.TryGetValue(mesh.Geometry, out var buffer))
        {
            buffer = new GeometryBatch(mesh.Geometry);
            _buffers.Add(mesh.Geometry, buffer);
        }
        var material = mesh.Material;
        Configure(material);
        if (material is ShaderMaterial custom)
        {
            BindCustom(custom, node);
        }
        else { BindStandard(material, node); }
        buffer.Submit(node as IInstances ?? _single);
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

    private void BindStandard(Material material, Object3D node)
    {
        _shader.Use();
        Matrix("world", node.MatrixWorld);
        Rgb("albedo", material.Color, 1);
        GL.Uniform1(_shader.Location("opacity"), (float)material.Opacity);
        GL.Uniform1(_shader.Location("lit"), material is MeshStandardMaterial ? 1 : 0);
        if (material is MeshStandardMaterial standard)
        {
            Rgb("emission", standard.Emissive, 1);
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
        _shader.Dispose();
        _disposed = true;
    }
}
