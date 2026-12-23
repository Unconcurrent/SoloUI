using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Linked program with a context-local uniform cache.</summary>
public sealed class ShaderProgram : IDisposable
{
    private readonly int _program;
    private readonly Dictionary<string, int> _locations = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Links a GLSL vertex and fragment pair in the current context.</summary>
    public ShaderProgram(string vertex, string fragment)
    {
        _program = GL.CreateProgram();
        try
        {
            Attach(ShaderType.VertexShader, vertex);
            Attach(ShaderType.FragmentShader, fragment);
            GL.LinkProgram(_program);
            GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linked);
            if (linked == 0) throw new InvalidOperationException(GL.GetProgramInfoLog(_program));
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

    /// <summary>Makes the program current.</summary>
    public void Use()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GL.UseProgram(_program);
    }

    /// <summary>Returns a cached binding or minus one for an inactive uniform.</summary>
    public int Location(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_locations.TryGetValue(name, out int location))
        {
            location = GL.GetUniformLocation(_program, name);
            _locations.Add(name, location);
        }
        return location;
    }

    /// <summary>Releases the program on the current context.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        GL.DeleteProgram(_program);
        _disposed = true;
    }
}
