using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Triangle orientations contributing fragments.</summary>
public enum Side
{
    /// <summary>Outward faces.</summary>
    Front,
    /// <summary>Inward faces.</summary>
    Back,
    /// <summary>Both orientations.</summary>
    DoubleSide
}

/// <summary>Color blending used for translucent draws.</summary>
public enum Blending
{
    /// <summary>Replace destination.</summary>
    None,
    /// <summary>Straight alpha.</summary>
    Normal,
    /// <summary>Add source weighted by its alpha.</summary>
    Additive,
    /// <summary>Use the material's explicit factors.</summary>
    Custom
}

/// <summary>GLSL 410 material with typed parameter bindings and a shared program per shader pair.</summary>
public class ShaderMaterial(string vertexShader, string fragmentShader) : Material
{
    private readonly Dictionary<string, IBinding> _bindings = new(StringComparer.Ordinal);

    /// <summary>Gets the vertex source.</summary>
    public string VertexShader { get; } = vertexShader;
    /// <summary>Gets the fragment source.</summary>
    public string FragmentShader { get; } = fragmentShader;

    /// <summary>Adds or replaces a uniform. Keep the returned handle for updates without relinking.</summary>
    public Uniform<T> Define<T>(string name, T initial)
    {
        var value = new Uniform<T>(initial);
        _bindings[name] = value;
        return value;
    }

    internal void Apply(ShaderProgram program)
    {
        int sampler = 0;
        foreach (var (name, binding) in _bindings)
        {
            int location = program.Location(name);
            if (location >= 0) { binding.Bind(location, ref sampler); }
        }
        GL.ActiveTexture(TextureUnit.Texture0);
    }
}

internal interface IBinding
{
    void Bind(int location, ref int sampler);
}

/// <summary>Typed material parameter. A shader receives the current value at draw time.</summary>
public sealed class Uniform<T> : IBinding
{
    private readonly float[]? _matrix;

    internal Uniform(T value)
    {
        Value = value;
        if (value is Matrix4) { _matrix = new float[16]; }
    }

    /// <summary>Gets or sets the value for the next draw.</summary>
    public T Value { get; set; }

    void IBinding.Bind(int location, ref int sampler)
    {
        switch (Value)
        {
            case float f: GL.Uniform1(location, f); break;
            case double d: GL.Uniform1(location, (float)d); break;
            case int n: GL.Uniform1(location, n); break;
            case bool b: GL.Uniform1(location, b ? 1 : 0); break;
            case Color c: GL.Uniform3(location, (float)c.R, (float)c.G, (float)c.B); break;
            case Vector2 v: GL.Uniform2(location, (float)v.X, (float)v.Y); break;
            case Vector3 v: GL.Uniform3(location, (float)v.X, (float)v.Y, (float)v.Z); break;
            case Vector4 v: GL.Uniform4(location, (float)v.X, (float)v.Y, (float)v.Z, (float)v.W); break;
            case Matrix4 m when _matrix is not null:
                m.ToArray(_matrix);
                GL.UniformMatrix4(location, 1, false, _matrix);
                break;
            case Texture texture:
                texture.Bind(sampler);
                GL.Uniform1(location, sampler++);
                break;
            default: throw new NotSupportedException("Unsupported shader uniform value.");
        }
    }
}
