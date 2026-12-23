using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

internal sealed class Bloom : IDisposable
{
    private const string _extract = """
        #version 410 core
        in vec3 vDir;
        out vec4 result;
        uniform sampler2D source;
        uniform float threshold;
        void main() {
            vec3 c=texture(source,vDir.xy*.5+.5).rgb;
            // One invalid highlight would otherwise propagate through every blur level.
            if(any(isnan(c)) || any(isinf(c))) c=vec3(0.);
            float y=dot(c,vec3(.2126,.7152,.0722));
            result=vec4(c*smoothstep(threshold,threshold+.01,y),1.);
        }
        """;

    private const string _gaussian = """
        #version 410 core
        in vec3 vDir;
        out vec4 result;
        uniform sampler2D source;
        uniform vec2 axis, pairs[11];
        uniform float center;
        uniform int count;
        void main() {
            vec2 uv=vDir.xy*.5+.5;
            vec3 c=texture(source,uv).rgb*center;
            for(int i=0;i<count;i++){
                vec2 offset=axis*pairs[i].x;
                c+=pairs[i].y*(texture(source,uv+offset).rgb+texture(source,uv-offset).rgb);
            }
            result=vec4(c,1.);
        }
        """;

    private sealed class Level(int radius) : IDisposable
    {
        internal readonly RenderTarget Horizontal = new(1, 1, false);
        internal readonly RenderTarget Vertical = new(1, 1, false);
        internal readonly float Center = Weight(radius, 0);
        internal readonly float[] Pairs = Kernel(radius);

        private static float Weight(int radius, int index)
        {
            double sigma = radius / 3.0;
            return (float)(.39894 * Math.Exp(-.5 * index * index / (sigma * sigma)) / sigma);
        }

        private static float[] Kernel(int radius)
        {
            // Linear filtering combines each adjacent pair in a single fetch.
            float[] pairs = new float[radius];
            for (int i = 1; i < radius; i += 2)
            {
                float a = Weight(radius, i);
                float b = i + 1 < radius ? Weight(radius, i + 1) : 0;
                pairs[i - 1] = i + b / (a + b);
                pairs[i] = a + b;
            }
            return pairs;
        }

        public void Dispose()
        {
            Horizontal.Dispose();
            Vertical.Dispose();
        }
    }

    private readonly FullscreenPass _highPass = new(_extract);
    private readonly FullscreenPass _blur = new(_gaussian);
    private readonly RenderTarget _bright = new(1, 1, false);
    private readonly Level[] _levels = [new(6), new(10), new(14), new(18), new(22)];

    internal void Draw(RenderTarget scene, float threshold)
    {
        int width = Math.Max(1, scene.Width / 2);
        int height = Math.Max(1, scene.Height / 2);
        _bright.SetSize(width, height);
        using var scope = new RenderScope(_bright);
        GL.BindTexture(TextureTarget.Texture2D, scene.Texture);
        _highPass.Program.Use();
        GL.Uniform1(_highPass.Program.Location("threshold"), threshold);
        _highPass.Draw();
        int source = _bright.Texture;
        var shader = _blur.Program;
        foreach (var level in _levels)
        {
            level.Horizontal.SetSize(width, height);
            level.Vertical.SetSize(width, height);
            level.Horizontal.Bind();
            GL.BindTexture(TextureTarget.Texture2D, source);
            shader.Use();
            GL.Uniform1(shader.Location("center"), level.Center);
            GL.Uniform1(shader.Location("count"), level.Pairs.Length / 2);
            GL.Uniform2(shader.Location("pairs[0]"), level.Pairs.Length / 2, level.Pairs);
            GL.Uniform2(shader.Location("axis"), 1f / width, 0f);
            _blur.Draw();
            level.Vertical.Bind();
            GL.BindTexture(TextureTarget.Texture2D, level.Horizontal.Texture);
            shader.Use();
            GL.Uniform2(shader.Location("axis"), 0f, 1f / height);
            _blur.Draw();
            source = level.Vertical.Texture;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        for (int i = 0; i < _levels.Length; i++)
        {
            GL.ActiveTexture(TextureUnit.Texture1 + i);
            GL.BindTexture(TextureTarget.Texture2D, _levels[i].Vertical.Texture);
        }
        GL.ActiveTexture(TextureUnit.Texture0);
    }

    public void Dispose()
    {
        foreach (var level in _levels) level.Dispose();
        _bright.Dispose();
        _highPass.Dispose();
        _blur.Dispose();
    }
}
