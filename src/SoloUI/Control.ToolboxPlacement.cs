using System.Drawing;

namespace SoloUI;

public abstract partial class Control
{
    internal bool HasOrdinaryStagedButtonLifetime() =>
        ((Action<Window>)OnAttached).Method.DeclaringType == typeof(Control) &&
        ((Action<Window>)OnDetached).Method.DeclaringType == typeof(Control) &&
        ((Action<bool>)Dispose).Method.DeclaringType == typeof(Control);

    internal Rectangle? ProjectFixedToolboxChild(Control sample, RectangleF slot, SizeF size,
        Alignment? horizontal, Alignment? vertical)
    {
        if (_usesScrollPlacement || _surface is not { } surface || IsLayoutDirty || IsMeasureDirty) { return null; }

        using var appearance = new ToolboxAppearanceScope(sample, this);
        var margin = sample.Margin;
        float scale = surface.Scale;
        var desired = new SizeF(LayoutRounding.CeilingSize(size.Width, scale) + margin.Horizontal,
            LayoutRounding.CeilingSize(size.Height, scale) + margin.Vertical);
        var placement = sample.AlignedPlacement(slot, horizontal ?? sample.HorizontalAlignment,
            vertical ?? sample.VerticalAlignment, size, desired);
        return PhysicalRectangle(placement, scale, _layoutPhysicalOrigin);
    }
}
