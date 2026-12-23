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

    /// <summary>Copies the current perspective lens and pose independently of its parent.</summary>
    public PerspectiveCamera Clone()
    {
        var result = new PerspectiveCamera(Fov, Aspect, Near, Far) { Name = Name, Zoom = Zoom };
        result.Position.Copy(Position);
        result.Up.Copy(Up);
        result.Quaternion.Copy(Quaternion);
        result.Scale.Copy(Scale);
        result.UpdateMatrixWorld();
        result.UpdateProjectionMatrix();
        return result;
    }

    /// <summary>Gets or sets the focal length multiplier.</summary>
    public double Zoom { get; set; } = 1;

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
        ProjectionMatrix.Value = Matrix4d.CreatePerspectiveFieldOfView(
            2 * Math.Atan(Math.Tan(Fov * Math.PI / 360) / Zoom), Aspect, Near, Far);
        ProjectionMatrixInverse.Copy(ProjectionMatrix).Invert();
    }
}

/// <summary>Parallel projection with independently adjustable bounds.</summary>
public class OrthographicCamera : Camera
{
    /// <summary>Creates a parallel lens. Near and far are distances along negative Z.</summary>
    public OrthographicCamera(double left = -1, double right = 1, double top = 1, double bottom = -1,
        double near = .1, double far = 2000)
    {
        (Left, Right, Top, Bottom, Near, Far) = (left, right, top, bottom, near, far);
        UpdateProjectionMatrix();
    }

    /// <summary>Gets or sets the left edge.</summary>
    public double Left { get; set; }
    /// <summary>Gets or sets the right edge.</summary>
    public double Right { get; set; }
    /// <summary>Gets or sets the top edge.</summary>
    public double Top { get; set; }
    /// <summary>Gets or sets the bottom edge.</summary>
    public double Bottom { get; set; }
    /// <summary>Gets or sets the near clipping distance.</summary>
    public double Near { get; set; }
    /// <summary>Gets or sets the far clipping distance.</summary>
    public double Far { get; set; }

    /// <inheritdoc/>
    public override void UpdateProjectionMatrix()
    {
        ProjectionMatrix.Value = Matrix4d.CreateOrthographicOffCenter(Left, Right, Bottom, Top, Near, Far);
        ProjectionMatrixInverse.Copy(ProjectionMatrix).Invert();
    }
}
