using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Converts a linear HDR scene to a display image with optional bloom and tone mapping.</summary>
public sealed class RenderPipeline : IDisposable
{
    private const string _output = """
        #version 410 core
        in vec3 vDir;
        out vec4 result;
        uniform sampler2D scene, glow[5];
        uniform float strength, radius, vignette, exposure;
        uniform bool filmic, encode;

        vec3 aces(vec3 c) {
            const mat3 inputMatrix=mat3(.59719,.076,.0284,.35458,.90834,.13383,.04823,.01566,.83777);
            const mat3 outputMatrix=mat3(1.60475,-.10208,-.00327,-.53108,1.10813,-.07276,-.07367,-.00605,1.07602);
            vec3 v=inputMatrix*(c*(exposure/.6));
            return clamp(outputMatrix*((v*(v+.0245786)-.000090537)/(v*(.983729*v+.432951)+.238081)),0.,1.);
        }

        void main(){
            vec2 uv=vDir.xy*.5+.5;
            vec4 color=texture(scene,uv);
            vec3 c=color.rgb;
            if(any(isnan(c)) || any(isinf(c))) c=vec3(0.);
            if(strength>0.) {
                for(int i=0;i<5;++i){
                    float weight=1.-float(i)*.2;
                    c+=texture(glow[i],uv).rgb*mix(weight,1.2-weight,radius)*strength;
                }
            }
            c*=1.-vignette*smoothstep(.24,.75,length(uv-.5));
            if(filmic)c=aces(c);
            if(encode)c=mix(12.92*c,1.055*pow(max(c,0.),vec3(1./2.4))-.055,step(.0031308,c));
            result=vec4(c,color.a);
        }
        """;

    private static readonly int[] _glowUnits = [1, 2, 3, 4, 5];
    // Without bloom the shader reads no glow, but a driver still checks that every sampler has a texture.
    private static readonly int[] _sceneUnits = [0, 0, 0, 0, 0];
    private readonly FullscreenPass _finish = new(_output);
    private Bloom? _bloom;
    private bool _disposed;

    /// <summary>Gets or sets the scale of the blurred highlights. Zero skips the blur passes.</summary>
    public float BloomStrength { get; set; }

    /// <summary>Gets or sets the blend from tight to diffuse bloom, from zero to one.</summary>
    public float BloomRadius { get; set; }

    /// <summary>Gets or sets the minimum linear luminance for bloom.</summary>
    public float BloomThreshold { get; set; } = 1;

    /// <summary>Gets or sets the amount of edge darkening.</summary>
    public float Vignette { get; set; }

    /// <summary>Gets or sets exposure before the ACES filmic curve.</summary>
    public float Exposure { get; set; } = 1;

    /// <summary>Gets or sets whether to apply the ACES filmic curve.</summary>
    public bool Filmic { get; set; } = true;

    /// <summary>Gets or sets whether to encode the output in sRGB. Disable for intermediate linear targets.</summary>
    public bool EncodeSrgb { get; set; } = true;

    /// <summary>Draws to the current viewport. Supply a separate destination with depth, blending and hardware sRGB disabled.</summary>
    public void Render(RenderTarget scene)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(scene);
        scene.Resolve();
        GL.ActiveTexture(TextureUnit.Texture0);
        bool blooms = BloomStrength > 0;
        if (blooms)
        {
            _bloom ??= new();
            _bloom.Draw(scene, BloomThreshold);
        }
        GL.BindTexture(TextureTarget.Texture2D, scene.Texture);
        var shader = _finish.Program;
        shader.Use();
        GL.Uniform1(shader.Location("glow[0]"), _glowUnits.Length, blooms ? _glowUnits : _sceneUnits);
        GL.Uniform1(shader.Location("strength"), BloomStrength);
        GL.Uniform1(shader.Location("radius"), BloomRadius);
        GL.Uniform1(shader.Location("vignette"), Vignette);
        GL.Uniform1(shader.Location("exposure"), Exposure);
        GL.Uniform1(shader.Location("filmic"), Filmic ? 1 : 0);
        GL.Uniform1(shader.Location("encode"), EncodeSrgb ? 1 : 0);
        _finish.Draw();
    }

    /// <summary>Releases intermediate render targets and shader programs on their owning context.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _bloom?.Dispose();
        _finish.Dispose();
        _disposed = true;
    }
}
