namespace SoloUI.Drawing;

internal sealed partial class PathFlattener
{
    private void SetOutputTransform(DeviceTransform? transform)
    {
        _outputTransform = transform;
        // Source-space subdivision must bound the error after the strongest affine magnification.
        double magnification = transform is { } value
            ? Math.Max(Math.Abs(value.A) + Math.Abs(value.C), Math.Abs(value.B) + Math.Abs(value.D)) * 2
            : 1;
        _tolerance = _defaultTolerance / Math.Max(1, magnification);
        _toleranceSquared = _tolerance * _tolerance;
    }
}
