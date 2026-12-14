using System.Runtime.InteropServices.JavaScript;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

internal static partial class BrowserInterop
{
    private static ScrollMomentum _horizontal, _vertical;

    // Distinguish scrolling from e.g. advancing a focused number field or zooming a plot.
    [JSExport]
    internal static int WheelPixels(int id, float x, float y, float dx, float dy, int modifiers, bool inertial)
    {
        var surface = Current?.Find(id);
        if (surface is null || !surface.Wheel(new(x, y), dx, dy, WheelUnit.Pixels, (KeyModifiers)modifiers, inertial)) { return 0; }
        return surface.Scrolled ? 2 : 1;
    }

    [JSExport]
    internal static void ReleaseWheel(double speedX, double speedY, float travelX, float travelY)
    {
        _horizontal.Release(speedX, travelX);
        _vertical.Release(speedY, travelY);
    }

    [JSExport]
    internal static float AdvanceWheel(bool horizontal, double seconds)
    {
        ref var motion = ref (horizontal ? ref _horizontal : ref _vertical);
        return motion.IsMoving ? motion.Next(seconds) : 0;
    }
}
