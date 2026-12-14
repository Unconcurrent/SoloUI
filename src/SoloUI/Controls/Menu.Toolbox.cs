using System.Drawing;

namespace SoloUI.Controls;

public partial class Menu
{
    internal (Rectangle Bounds, SizeF DesiredSize) ReadToolboxRow(MenuItem? specimen, MenuItem? removed = null)
    {
        if (IsMeasureDirty || IsLayoutDirty || Surface?.TextRenderer is not { } renderer) { return default; }
        var padding = Padding;
        float top = padding.Top;
        float width = _minimumWidth;
        float height = 0;
        foreach (var child in PublicChildren)
        {
            if (child.IsMeasureDirty || child.IsLayoutDirty) { return default; }
            if (!child.Visible || ReferenceEquals(child, removed)) { continue; }
            var desired = child.DesiredSize;
            top += desired.Height;
            height += desired.Height;
            width = MathF.Max(width, desired.Width);
        }

        var added = specimen?.MeasureToolboxMenuRow(this, renderer) ?? SizeF.Empty;
        var desiredContent = padding.Outset(new SizeF(MathF.Max(width, added.Width), height + added.Height));
        float rowWidth = RowWidth(LocalBounds.Width);
        var placement = new RectangleF(padding.Left, top - (float)_scroll.RenderedY, rowWidth, added.Height);
        return (ProjectChildDeviceBounds(placement), ProjectedDesiredSize(desiredContent));
    }
}
