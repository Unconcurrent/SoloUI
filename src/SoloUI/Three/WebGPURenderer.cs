namespace SoloUI.Three;

/// <summary>Compatibility entry point for Three applications selecting the forced OpenGL backend.</summary>
public sealed class WebGPURenderer : WebGLRenderer
{
    /// <summary>Creates the desktop renderer on the current context. Only the forced GL backend is available.</summary>
    public WebGPURenderer(bool forceWebGL)
    {
        if (!forceWebGL)
        {
            Dispose();
            throw new NotSupportedException("Select forceWebGL for SoloUI's OpenGL renderer.");
        }
        AutoClear = true;
    }

    /// <summary>Returns the device name from the active GL context.</summary>
    public string Adapter { get; } = OpenTK.Graphics.OpenGL4.GL.GetString(OpenTK.Graphics.OpenGL4.StringName.Renderer) ?? string.Empty;

    /// <summary>Validates the current context. Shader allocation is synchronous.</summary>
    public ValueTask InitAsync()
    {
        if (Adapter.Length == 0) throw new InvalidOperationException("Make the GPUWindow context current before initialization.");
        return default;
    }
}
