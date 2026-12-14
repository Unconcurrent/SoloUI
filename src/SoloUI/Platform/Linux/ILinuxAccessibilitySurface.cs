using System.Drawing;

namespace SoloUI.Platform.Linux;

// Native geometry and invocation remain with the surface that owns them.
internal interface ILinuxAccessibilitySurface
{
    WindowHost? AccessibilityHost { get; }
    float AccessibilityScale { get; }
    bool AccessibilityRetired { get; }
    (double X, double Y)? AccessibilityScreenPoint(PointF logical);
    ValueTask<bool> InvokeAccessibilityAsync(Control recipient, Func<ValueTask<bool>> action);
}
