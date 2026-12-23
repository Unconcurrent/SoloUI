using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

// A single triangle covers the current viewport without a diagonal seam.
/// <summary>Draws a GLSL fragment program across the current OpenGL viewport.</summary>
public sealed class FullscreenPass : IDisposable
{
    private const string _vertex = """
        #version 410 core
        out vec3 vDir;
        void main() {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2) * 2.0 - 1.0;
            vDir = vec3(p, 0.0);
            gl_Position = vec4(p, 0.0, 1.0);
        }
        """;

    private readonly int _program;
    private readonly int _vao;
    private bool _disposed;

    /// <summary>Links the fragment shader against a fullscreen triangle with a vDir varying.</summary>
    public FullscreenPass(string fragment)
    {
        _program = GL.CreateProgram();
        try
        {
            Attach(ShaderType.VertexShader, _vertex);
            Attach(ShaderType.FragmentShader, fragment);
            GL.LinkProgram(_program);
            GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linked);
            if (linked == 0) throw new InvalidOperationException(GL.GetProgramInfoLog(_program));
            _vao = GL.GenVertexArray();
        }
        catch
        {
            GL.DeleteProgram(_program);
            throw;
        }
    }

    private void Attach(ShaderType stage, string source)
    {
        int shader = GL.CreateShader(stage);
        try
        {
            GL.ShaderSource(shader, source);
            GL.CompileShader(shader);
            GL.GetShader(shader, ShaderParameter.CompileStatus, out int compiled);
            if (compiled == 0) throw new InvalidOperationException($"{stage} {GL.GetShaderInfoLog(shader)}");
            GL.AttachShader(_program, shader);
        }
        finally
        {
            GL.DeleteShader(shader);
        }
    }

    /// <summary>Draws to the current target with its context current.</summary>
    public void Draw()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.UseProgram(_program);
        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        GL.BindVertexArray(0);
        GL.UseProgram(0);
    }

    /// <summary>Releases the program and vertex array on their owning context.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_program);
        _disposed = true;
    }
}
