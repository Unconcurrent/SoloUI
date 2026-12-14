using System.Drawing;

namespace SoloUI;

internal sealed partial class SurfaceRoot
{
    // Null means that the native surface is visible in full. Browser hosts may be
    // scrolled or clipped without resizing the logical window.
    internal Rectangle? Viewport { get; private set; }
    private bool _viewportChanged;

    internal void SetViewport(Rectangle visible)
    {
        if (visible == Viewport) { return; }
        var prior = Viewport;
        Viewport = visible;
        _viewportChanged = true;
        if (prior is null) { return; }
        Span<Rectangle> exposed = stackalloc Rectangle[4];
        int count = DamageRegion.Subtract(visible, prior.Value, exposed, 0);
        for (int i = 0; i < count; i++) { AddDamage(exposed[i]); }
        RequestFrame();
    }

    internal void ArrangeExposed()
    {
        if (!_viewportChanged || Viewport is not { } clip) { return; }
        _viewportChanged = false;
        Root.ArrangeExposed(clip);
    }
}

public partial class Control
{
    private bool _awaitingExposure;

    internal void ArrangeExposed(Rectangle clip)
    {
        if (!Visible || !PhysicalBounds.IntersectsWith(clip)) { return; }
        if (_awaitingExposure)
        {
            ArrangeContent(Bounds.Size);
            return;
        }
        foreach (var child in Children) { child.ArrangeExposed(clip); }
    }
}
