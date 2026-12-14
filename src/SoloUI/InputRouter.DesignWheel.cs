using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private bool CanRevealViewport(DesignSurface design, int route) =>
        !_wheelInput.IsInertial && !_isWheelContinuation && _wheelInput.Modifiers == KeyModifiers.None &&
        CanRevealDesignViewport(design, route);

    private bool CanRevealDesignViewport(DesignSurface design, int route) =>
        ReferenceEquals(_surface.Root, design.Window) &&
        Capture is null && !design.HasLiveToolboxDrag && IsCurrent(route) && _routeHost is { IsRetiring: false } &&
        design.AllowsViewportWheel?.Invoke() == true;

    private void RevealViewports(DesignSurface design, int route)
    {
        // Only the original hit-to-root path participates. Ordinary depth needs no allocation.
        int count = _route.Count;
        Span<WheelEdge> edges = count <= 64 ? stackalloc WheelEdge[count] : new WheelEdge[count];
        for (int index = 0; index < count; index++)
        {
            var control = _route[index];
            edges[index] = new(control.Attachment, control.ParentRevision);
        }

        for (int index = 0; index < count; index++)
        {
            if (_wheelArgs.Handled || !CanRevealDesignViewport(design, route)) { return; }
            if (_route[index] is ScrollView view && view.GetType() == typeof(ScrollView))
            {
                if (!IsWheelPathCurrent(edges)) { return; }
                ConsumeDesignViewport(design, view, route);
            }
            else if (_route[index] is ItemView { UsesStockDesignerViewport: true } items &&
                (!IsWheelPathCurrent(edges) || !ConsumeDesignItems(design, items, route)))
            {
                return;
            }
        }
    }

    private bool IsWheelPathCurrent(ReadOnlySpan<WheelEdge> edges)
    {
        for (int index = 0; index < edges.Length; index++)
        {
            var control = _route[index];
            if (edges[index] != new WheelEdge(control.Attachment, control.ParentRevision) || !CanReceive(control)) { return false; }
        }
        return true;
    }

    private void ConsumeDesignViewport(DesignSurface design, ScrollView view, int route)
    {
        var clip = view.ViewportClip;
        if (!view.HasScrollGeometry || clip is not { Width: > 0, Height: > 0 }) { return; }
        bool covered = design.OverlayCovers?.Invoke(clip) == true;
        var before = view.ScrollOffset;
        view.ConsumeViewportWheel(_wheelArgs);
        if (covered && IsCurrent(route) && view.ScrollOffset != before)
        {
            // A copy cannot retain an overlay that covered the old content position.
            _surface.AddDamage(clip);
        }
    }

    private bool ConsumeDesignItems(DesignSurface design, ItemView view, int route)
    {
        var visible = WindowFrame.ClipOf(view);
        if (visible is not { Width: > 0, Height: > 0 }) { return true; }
        var clip = System.Drawing.Rectangle.Intersect(view.ScrollCopyArea, visible);
        bool covered = clip is { Width: > 0, Height: > 0 } && design.OverlayCovers?.Invoke(clip) == true;
        double before = view.RenderedRowOffset;
        bool current = view.ConsumeItemWheel(_wheelArgs, design, route);
        if (covered && IsCurrent(route) && view.RenderedRowOffset != before)
        {
            _surface.AddDamage(clip);
        }
        return current;
    }

    private readonly record struct WheelEdge(int Attachment, int ParentRevision);
}
