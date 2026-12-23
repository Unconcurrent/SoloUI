using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Restores the GL draw and read targets, viewport and scissor at the end of a nested render pass.</summary>
public readonly ref struct RenderScope
{
    private readonly int _draw, _read;
    private readonly OpenTK.Mathematics.Vector4i _viewport, _scissor;
    private readonly bool _clip;

    /// <summary>Binds the target with scissoring disabled for the nested pass.</summary>
    public RenderScope(RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        GL.GetInteger(GetPName.DrawFramebufferBinding, out _draw);
        GL.GetInteger(GetPName.ReadFramebufferBinding, out _read);
        int[] bounds = new int[4];
        GL.GetInteger(GetPName.Viewport, bounds);
        _viewport = new(bounds[0], bounds[1], bounds[2], bounds[3]);
        GL.GetInteger(GetPName.ScissorBox, bounds);
        _scissor = new(bounds[0], bounds[1], bounds[2], bounds[3]);
        _clip = GL.IsEnabled(EnableCap.ScissorTest);
        target.Bind();
        GL.Disable(EnableCap.ScissorTest);
    }

    /// <summary>Restores the enclosing pass, including its attachments and draw buffers.</summary>
    public void Dispose()
    {
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _draw);
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _read);
        GL.Viewport(_viewport.X, _viewport.Y, _viewport.Z, _viewport.W);
        GL.Scissor(_scissor.X, _scissor.Y, _scissor.Z, _scissor.W);
        if (_clip) { GL.Enable(EnableCap.ScissorTest); }
        else { GL.Disable(EnableCap.ScissorTest); }
    }
}
