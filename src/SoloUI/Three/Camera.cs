using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>A scene node looking along its negative Z axis.</summary>
public abstract class Camera : Object3D
{
    /// <summary>Gets the view transformation.</summary>
    public Matrix4 MatrixWorldInverse { get; } = new();
    /// <summary>Gets the projection transformation.</summary>
    public Matrix4 ProjectionMatrix { get; } = new();
    /// <summary>Gets the inverse projection.</summary>
    public Matrix4 ProjectionMatrixInverse { get; } = new();

    /// <inheritdoc/>
    public override void UpdateMatrixWorld()
    {
        base.UpdateMatrixWorld();
        MatrixWorldInverse.Copy(MatrixWorld).Invert();
    }

    /// <summary>Rebuilds the projection after changing lens parameters.</summary>
    public abstract void UpdateProjectionMatrix();
}

/// <summary>Perspective projection using a vertical field of view in degrees.</summary>
public class PerspectiveCamera : Camera
{
    /// <summary>Creates a perspective lens.</summary>
    public PerspectiveCamera(double fov = 50, double aspect = 1, double near = 0.1, double far = 2000)
    {
        (Fov, Aspect, Near, Far) = (fov, aspect, near, far);
        UpdateProjectionMatrix();
    }

    /// <summary>Gets or sets the vertical angle in degrees.</summary>
    public double Fov { get; set; }
    /// <summary>Gets or sets viewport width divided by height.</summary>
    public double Aspect { get; set; }
    /// <summary>Gets or sets the near clipping distance.</summary>
    public double Near { get; set; }
    /// <summary>Gets or sets the far clipping distance.</summary>
    public double Far { get; set; }

    /// <inheritdoc/>
    public override void UpdateProjectionMatrix()
    {
        ProjectionMatrix.Value = Matrix4d.CreatePerspectiveFieldOfView(Fov * Math.PI / 180, Aspect, Near, Far);
        ProjectionMatrixInverse.Copy(ProjectionMatrix).Invert();
    }
}
