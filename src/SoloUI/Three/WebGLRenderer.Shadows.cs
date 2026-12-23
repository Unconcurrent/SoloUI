using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Settings for the directional depth pass. The renderer owns the depth allocation.</summary>
public sealed class DirectionalLightShadow
{
    /// <summary>Gets the light's orthographic projection.</summary>
    public OrthographicCamera Camera { get; } = new(-5, 5, 5, -5, .5, 500);
    /// <summary>Gets the requested square depth texture dimensions.</summary>
    public Vector2 MapSize { get; } = new(512, 512);
    /// <summary>Gets or sets the bias applied to comparison depth.</summary>
    public double Bias { get; set; }
    /// <summary>Gets or sets the displacement along the world normal.</summary>
    public double NormalBias { get; set; }
    /// <summary>Gets or sets whether to refresh on every draw.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Gets or sets whether to redraw a cached shadow on the next pass.</summary>
    public bool NeedsUpdate { get; set; } = true;
}

public partial class WebGLRenderer
{
    private const string _occluder = """
        #version 410 core
        layout(location=0) in vec3 position;
        layout(location=3) in mat4 instance;
        uniform mat4 lightProjection,world;
        void main(){gl_Position=lightProjection*world*instance*vec4(position,1.);}
        """;
    private readonly Matrix4 _sun = new();
    private ShaderProgram? _depth;
    private ShadowMap? _shadow;
    private DirectionalLight? _caster;
    private int _shadowIndex;

    /// <summary>Gets or sets whether the first shadow-casting directional light uses PCF filtering.</summary>
    public bool ShadowsEnabled { get; set; }

    private void UpdateShadow()
    {
        DirectionalLight? selected = null;
        _shadowIndex = 0;
        if (ShadowsEnabled)
        {
            foreach (var light in _lights)
            {
                if (light is DirectionalLight { CastShadow: true } key) { selected = key; break; }
                if (light is DirectionalLight or PointLight) _shadowIndex++;
            }
        }
        if (selected is null)
        {
            _caster = null;
            _shadow?.Dispose();
            _shadow = null;
            return;
        }
        var settings = selected.Shadow;
        int size = checked((int)settings.MapSize.X);
        if (settings.MapSize.Y != size) throw new NotSupportedException("Directional shadow maps must be square.");
        if (!settings.NeedsUpdate && !settings.AutoUpdate && _caster == selected && _shadow?.Size == size) return;
        if (_shadow?.Size != size)
        {
            _shadow?.Dispose();
            _shadow = new ShadowMap(size);
        }
        var camera = settings.Camera;
        camera.Position.SetFromMatrixPosition(selected.MatrixWorld);
        camera.LookAt(_position.SetFromMatrixPosition(selected.Target.MatrixWorld));
        camera.UpdateProjectionMatrix();
        camera.UpdateMatrixWorld();
        _sun.MultiplyMatrices(camera.ProjectionMatrix, camera.MatrixWorldInverse);
        _depth ??= new ShaderProgram(_occluder, "#version 410 core\nvoid main(){}");
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int draw);
        GL.GetInteger(GetPName.ReadFramebufferBinding, out int read);
        bool clipped = GL.IsEnabled(EnableCap.ScissorTest);
        try
        {
            GL.Disable(EnableCap.ScissorTest);
            GL.Disable(EnableCap.CullFace);
            _shadow.Bind();
            _depth.Use();
            _sun.ToArray(_matrix);
            GL.UniformMatrix4(_depth.Location("lightProjection"), 1, false, _matrix);
            foreach (var node in _casters)
            {
                var mesh = (IMesh)node;
                node.MatrixWorld.ToArray(_matrix);
                GL.UniformMatrix4(_depth.Location("world"), 1, false, _matrix);
                BufferFor(mesh.Geometry).Submit(node as IInstances ?? _single);
            }
            _caster = selected;
            settings.NeedsUpdate = false;
        }
        finally
        {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
            GL.Viewport(_viewport[0], _viewport[1], _viewport[2], _viewport[3]);
            if (clipped) GL.Enable(EnableCap.ScissorTest);
        }
    }

    private void BindShadow()
    {
        GL.Uniform1(_shader.Location("shadowMap"), 3);
        if (_caster is null || _shadow is null) return;
        Matrix("lightProjection", _sun);
        GL.Uniform1(_shader.Location("shadowIndex"), _shadowIndex);
        GL.Uniform2(_shader.Location("bias"), (float)_caster.Shadow.Bias, (float)_caster.Shadow.NormalBias);
        GL.ActiveTexture(TextureUnit.Texture3);
        GL.BindTexture(TextureTarget.Texture2D, _shadow.Texture);
        GL.ActiveTexture(TextureUnit.Texture0);
    }
}
