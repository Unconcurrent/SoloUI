using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

// A single triangle covers the current viewport without a diagonal seam.
/// <summary>Draws a GLSL fragment program across the current OpenGL viewport.</summary>
public sealed class FullscreenPass : IDisposable
{
    internal const string VertexSource = """
        #version 410 core
        out vec3 vDir;
        void main() {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2) * 2.0 - 1.0;
            vDir = vec3(p, 0.0);
            gl_Position = vec4(p, 0.0, 1.0);
        }
        """;

    private readonly int _vao;
    private bool _disposed;

    /// <summary>Gets the shader for setting uniforms before drawing.</summary>
    public ShaderProgram Program { get; }

    /// <summary>Links the fragment shader against a fullscreen triangle with a vDir varying.</summary>
    public FullscreenPass(string fragment)
    {
        Program = new ShaderProgram(VertexSource, fragment);
        _vao = GL.GenVertexArray();
    }

    /// <summary>Draws to the current target with its context current.</summary>
    public void Draw()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Program.Use();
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
        Program.Dispose();
        _disposed = true;
    }
}
