namespace SoloUI.Three;

/// <summary>A translated GLSL expression with a typed result. The application supplies the shader implementation.</summary>
public sealed record Node<T>(string Expression);

/// <summary>Direct GLSL implementation of a translated node material.</summary>
public class NodeMaterial(string vertexShader, string fragmentShader) : ShaderMaterial(vertexShader, fragmentShader)
{
    /// <summary>Creates a white fullscreen material.</summary>
    public NodeMaterial() : this(new Node<Vector4>("vec4(1.)")) { }

    /// <summary>Creates a fullscreen material. Use vDir.xy * .5 + .5 as the normalized UV.</summary>
    public NodeMaterial(string fragmentShader) : this(FullscreenPass.VertexSource, fragmentShader) { }

    /// <summary>Creates a fullscreen RGBA expression with optional helper functions and uniforms.</summary>
    public NodeMaterial(Node<Vector4> output) : this(output, "") { }

    /// <summary>Creates a fullscreen expression with GLSL declarations.</summary>
    public NodeMaterial(Node<Vector4> output, string declarations) : this($$"""
        #version 410 core
        in vec3 vDir;
        out vec4 result;
        {{declarations}}
        void main(){
            vec2 uv=vDir.xy*.5+.5;
            result={{output.Expression}};
        }
        """) { }
}

/// <summary>Unlit surface using a translated GLSL color expression.</summary>
public class MeshBasicNodeMaterial(Node<Vector4> color, string declarations = "") : NodeMaterial(
    """
    #version 410 core
    layout(location=0) in vec3 position;
    layout(location=2) in vec2 uv;
    layout(location=3) in mat4 instance;
    layout(location=7) in vec3 instanceColor;
    uniform mat4 modelMatrix,viewProjection;
    out vec2 tex;
    out vec3 tint,positionWorld;
    void main(){
        tex=uv;
        tint=instanceColor;
        vec4 p=modelMatrix*instance*vec4(position,1.);
        positionWorld=p.xyz;
        gl_Position=viewProjection*p;
    }
    """,
    $$"""
    #version 410 core
    in vec2 tex;
    in vec3 tint,positionWorld;
    out vec4 result;
    {{declarations}}
    void main(){
        vec2 uv=tex;
        result={{color.Expression}};
    }
    """)
{
    /// <summary>Creates an unlit material using the instance tint.</summary>
    public MeshBasicNodeMaterial() : this(new Node<Vector4>("vec4(tint,1.)")) { }
}

/// <summary>Lit material with a translated surface contribution before direct and environment lighting.</summary>
public class MeshStandardNodeMaterial : MeshStandardMaterial
{
    /// <summary>Modifies base, n, lightEmission, surfaceRoughness and surfaceMetalness in linear working space.</summary>
    /// <remarks>positionGeometry, geometryColor and instanceTint preserve the separate local inputs.</remarks>
    public string SurfaceShader { get; set; } = string.Empty;
}

/// <summary>A fullscreen draw using a translated fragment shader with typed uniforms.</summary>
public sealed class QuadMesh : IDisposable
{
    private readonly FullscreenPass _pass;

    /// <summary>Creates the fullscreen triangle in the current context.</summary>
    public QuadMesh(NodeMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        Material = material;
        _pass = new FullscreenPass(material.FragmentShader);
    }

    /// <summary>Gets the material and its uniform bindings.</summary>
    public NodeMaterial Material { get; }

    /// <summary>Renders to the active target and viewport.</summary>
    public void Render(WebGLRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        renderer.ResetState();
        _pass.Program.Use();
        Material.Apply(_pass.Program);
        _pass.Draw();
    }

    /// <summary>Releases program and vertex array resources.</summary>
    public void Dispose() => _pass.Dispose();
}
