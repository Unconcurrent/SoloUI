using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls;

internal readonly record struct TabToolboxProjection(RectangleF Strip, RectangleF Header, Rectangle Body,
    Rectangle StripDevice, Rectangle Clip, float Offset, int Index, int Selected, Theme Theme, Font Font,
    DesignMoveGeometry? Reflow = null);

internal sealed partial class TabStrip
{
    internal TabToolboxProjection? ProjectAppend(string caption)
    {
        if (_view.IsMeasureDirty || _view.IsLayoutDirty || IsMeasureDirty || IsLayoutDirty ||
            _count != _view.Pages.Count || Surface is not { } surface) { return null; }
        float total = ProspectiveWidth(caption);
        if (_view.MeasureToolboxBand(total) is not { } desired) { return null; }
        var band = _view.DesignTrailingBand;
        var (stripSlot, bodySlot, trailingSlot) = _view.TabSlots(_view.LocalBounds.Size, desired.Height, band.DesiredSize.Width, total);
        if (_view.TrailingContent is { Visible: true } && _view.ProjectChildDeviceBounds(trailingSlot) != band.PhysicalBounds)
        {
            return null;
        }
        var stripDevice = _view.ProjectChildDeviceBounds(stripSlot);
        var body = _view.SelectedPage?.PhysicalBounds ?? _view.ProjectChildDeviceBounds(bodySlot);
        return ProjectAppend(total, stripDevice, body, WindowFrame.ClipOf(_view), surface.Scale);
    }

    internal float ProspectiveWidth(string caption) => _naturalWidth + MeasureHeader(caption, false, null).Compact;

    internal TabToolboxProjection? ProjectAppend(float total, Rectangle stripDevice, Rectangle body,
        Rectangle ownerClip, float scale)
    {
        var size = new SizeF(LayoutRounding.LogicalEdge(stripDevice.Width, scale),
            LayoutRounding.LogicalEdge(stripDevice.Height, scale));
        if (size.Width <= 0 || size.Height <= 0) { return null; }
        int index = _count;
        int selected = _view.SelectedIndex < 0 ? index : _view.SelectedIndex;
        var layout = ProjectHeaders(size, scale, total - _naturalWidth);
        var viewport = new SizeF(layout.Lane, size.Height);
        var (pixels, limit) = _scroll.ProjectGeometry(new SizeF(layout.Width, size.Height), viewport, scale);
        var requested = RevealOffset(layout.Start(selected), layout.End(selected), layout.Lane, (float)(pixels.X / (double)scale));
        var offset = Scroll.ProjectRequestedOffset(requested, limit.X, scale);
        var strip = new RectangleF(new PointF(LayoutRounding.LogicalEdge(stripDevice.X, scale),
            LayoutRounding.LogicalEdge(stripDevice.Y, scale)), size);
        var header = layout.Bounds(index, strip.Height, offset);
        header.Offset(strip.Location);
        var clip = Rectangle.Intersect(ownerClip, stripDevice);
        var headers = new RectangleF(strip.Location, viewport);
        var visible = Rectangle.Intersect(DeviceBounds(header, scale), Rectangle.Intersect(clip, DeviceBounds(headers, scale)));
        if (visible.Width == 0 || visible.Height == 0) { return null; }
        return new(strip, header, body, stripDevice, clip, offset, index, selected, EffectiveTheme, Font);
    }

    internal bool MatchesAppend(TabToolboxProjection projection)
    {
        if (_view.IsLayoutDirty || _view.IsMeasureDirty || IsLayoutDirty || IsMeasureDirty ||
            _count != projection.Index + 1 || _view.SelectedIndex != projection.Selected)
        {
            return false;
        }

        var header = TabBounds(projection.Index);
        header.Offset(WindowOrigin);
        return header == projection.Header && PhysicalBounds == projection.StripDevice &&
            WindowFrame.ClipOf(this) == projection.Clip && Offset == projection.Offset &&
            _view.SelectedPage?.PhysicalBounds == projection.Body && EffectiveTheme == projection.Theme &&
            Font == projection.Font && projection.Reflow?.MatchesLiveLayout() != false;
    }

    internal void PaintAppend(Canvas canvas, TabToolboxProjection projection, string caption)
    {
        if (_count != projection.Index) { return; }
        PaintStripFace(canvas, projection.Strip, projection.Theme);
        float scale = canvas.Scale;
        var size = projection.Strip.Size;
        var layout = ProjectHeaders(size, scale, ProspectiveWidth(caption) - _naturalWidth);
        using (canvas.Clip(new RectangleF(projection.Strip.Location, new SizeF(layout.Lane, size.Height))))
        {
            PaintAppendHeaders(canvas, projection, caption, scale, layout);
        }

        var slot = OverflowSlot(size, layout.Lane);
        slot.Offset(projection.Strip.Location);
        PaintOverflow(canvas, projection.Theme, slot, false, false);
    }

    private void PaintAppendHeaders(Canvas canvas, TabToolboxProjection projection, string caption, float scale, HeaderLayout layout)
    {
        float left = LayoutRounding.LogicalEdge(projection.Clip.Left - projection.StripDevice.Left, scale);
        float right = Math.Min(layout.Lane, LayoutRounding.LogicalEdge(projection.Clip.Right - projection.StripDevice.Left, scale));
        for (int index = layout.FirstVisible(projection.Offset + left); index >= 0 && index < _count; index++)
        {
            var tab = layout.Bounds(index, projection.Strip.Height, projection.Offset);
            if (tab.X >= right) { break; }
            tab.Offset(projection.Strip.Location);
            var page = _view.Pages[index];
            PaintToolboxTab(canvas, projection, tab, page.HeaderText, page, index);
        }

        PaintToolboxTab(canvas, projection, projection.Header, caption, null, projection.Index);
    }

    private void PaintToolboxTab(Canvas canvas, TabToolboxProjection projection, RectangleF tab, string caption, TabPage? page, int index)
    {
        bool selected = index == projection.Selected;
        var header = PrepareHeader(projection.Theme, tab, page, selected, index == HoverTab);
        header.PaintFace(canvas);
        var bounds = header.Caption;
        if (caption.Length > 0 && bounds.Width > 0 && bounds.Height > 0)
        {
            canvas.DrawString(caption, projection.Font, bounds, header.CaptionInk,
                horizontalAlignment: CaptionAlignment, verticalAlignment: Alignment.Center,
                trimming: TextTrimming.CharacterEllipsis);
        }
    }

    private static Rectangle DeviceBounds(RectangleF rectangle, float scale) =>
        Rectangle.FromLTRB(LayoutRounding.PhysicalEdge(rectangle.Left, scale), LayoutRounding.PhysicalEdge(rectangle.Top, scale),
            LayoutRounding.PhysicalEdge(rectangle.Right, scale), LayoutRounding.PhysicalEdge(rectangle.Bottom, scale));
}
