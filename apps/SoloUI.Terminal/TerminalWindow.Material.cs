using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private List<MaterialRegion> _material = [], _nextMaterial = [];

    internal override void ArrangeClientMaterial(Rectangle client, DamageRegion damage)
    {
        _nextMaterial.Clear();
        AddMaterial(_tabs.SelectedPage?.Content, client);
        for (int i = 0; i < Math.Max(_material.Count, _nextMaterial.Count); i++)
        {
            var old = i < _material.Count ? _material[i] : default;
            var next = i < _nextMaterial.Count ? _nextMaterial[i] : default;
            if (old == next) { continue; }
            damage.Add(old.Bounds);
            damage.Add(next.Bounds);
        }
        (_material, _nextMaterial) = (_nextMaterial, _material);
    }

    private void AddMaterial(Control? content, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) { return; }
        if (content is SplitView split)
        {
            var first = split.First is { Visible: true } a ? a : null;
            var second = split.Second is { Visible: true } b ? b : null;
            if (first is null || second is null) { AddMaterial(first ?? second, bounds); return; }
            bool horizontal = split.Orientation == Orientation.Horizontal;
            var secondSlot = split.DesignPane(first: false).PhysicalBounds;
            int x = horizontal ? Math.Clamp(secondSlot.Left, bounds.Left, bounds.Right) : bounds.Right;
            int y = horizontal ? bounds.Bottom : Math.Clamp(secondSlot.Top, bounds.Top, bounds.Bottom);
            AddMaterial(first, Rectangle.FromLTRB(bounds.Left, bounds.Top, x, y));
            AddMaterial(second, Rectangle.FromLTRB(horizontal ? x : bounds.Left, horizontal ? bounds.Top : y,
                bounds.Right, bounds.Bottom));
            return;
        }
        if (content is TerminalSlot slot) { content = slot.Pane; }
        if (content is TerminalView { Visible: true } pane)
        {
            _nextMaterial.Add(ReadMaterial(pane, bounds));
            return;
        }
        int start = _nextMaterial.Count;
        _nextMaterial.Add(new(bounds, EffectiveBackdrop.WithOpacity(_profile.Background), null, default));
        if (content is null) { return; }

        // Authored tabs can put a TerminalSlot anywhere. Use its clipped, arranged extent rather than extending it
        // into the surrounding controls, and replace that part of the window material instead of blending it twice.
        Span<Rectangle> remainder = stackalloc Rectangle[4];
        foreach (var nested in Panes(content))
        {
            if (!VisibleWithin(nested, content)) { continue; }
            var slotBounds = Rectangle.Intersect(bounds, nested.PhysicalBounds);
            for (var parent = nested.Parent; parent is not null; parent = parent.Parent)
            {
                slotBounds = Rectangle.Intersect(slotBounds, parent.PhysicalBounds);
                if (parent == content) { break; }
            }
            if (slotBounds.Width <= 0 || slotBounds.Height <= 0) { continue; }
            for (int i = _nextMaterial.Count - 1; i >= start; i--)
            {
                var old = _nextMaterial[i];
                if (!old.Bounds.IntersectsWith(slotBounds)) { continue; }
                _nextMaterial.RemoveAt(i);
                int count = DamageRegion.Subtract(old.Bounds, slotBounds, remainder, 0);
                for (int piece = 0; piece < count; piece++)
                {
                    _nextMaterial.Add(old with { Bounds = remainder[piece] });
                }
            }
            _nextMaterial.Add(ReadMaterial(nested, slotBounds));
        }
    }

    private static MaterialRegion ReadMaterial(TerminalView pane, Rectangle bounds)
    {
        var (color, gradient) = pane.ReadClientMaterial();
        return new(bounds, color, gradient, new(pane.LayoutPhysicalOrigin.X, pane.LayoutPhysicalOrigin.Y));
    }

    internal override void PaintClientMaterial(in PaintContext context, WindowBackdrop backdrop)
    {
        foreach (var region in _material)
        {
            if (region.Gradient is { } gradient && context.Canvas.ExportTarget is null)
            {
                context.Canvas.FillPhysicalRectangle(region.Bounds, gradient, region.Origin);
            }
            else { context.Canvas.FillPhysicalRectangle(region.Bounds, region.Color); }
        }
    }

    private readonly record struct MaterialRegion(Rectangle Bounds, Color Color, LinearGradient? Gradient, PhysicalPoint Origin);
}
