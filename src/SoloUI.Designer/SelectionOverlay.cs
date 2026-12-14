using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Designer;

internal sealed class SelectionOverlay : VisualPart
{
    private const float _handleSize = 12;
    private const float _handleSeparation = _handleSize + 4;

    internal Edges ResizeEdges { get; set; }
    internal Edges ResizeCandidates { get; set; }
    internal Control? Hover { get; set; }
    internal Control? Selection { get; set; }
    internal Control[] Group { get; set; } = [];
    internal RectangleF? Marquee { get; set; }
    internal RectangleF[]? GroupPreview { get; set; }
    internal RectangleF? RevealCue { get; set; }
    internal ToolboxImageState? ToolboxImagePaint { get; set; }
    internal ToolboxModelState? ToolboxModelPaint { get; set; }

    internal readonly record struct ToolboxModelState(Control Owner, object Model, RectangleF Bounds, Rectangle Clip, Rectangle Damage)
    {
        internal DesignMoveGeometry? Reflow => Model switch
        {
            Controls.TabToolboxProjection tab => tab.Reflow,
            Controls.TableToolboxColumns table => table.Reflow,
            DesignerSession.ToolboxBarPartPaint bar => bar.Reflow,
            DesignerSession.ToolboxMenuTitlePaint title => title.Reflow,
            _ => null,
        };
    }

    internal readonly record struct ToolboxImageState(SoloUI.Drawing.Bitmap Image, RectangleF Bounds, Rectangle Clip, Rectangle Damage,
        Controls.GroupBox? EmptyGroup, Control Owner, Controls.RadioButton? EmptyRadio = null, Control? TextSpecimen = null);
    internal RectangleF? ToolboxCue => ToolboxModelPaint?.Bounds ?? ToolboxImagePaint?.Bounds;

    internal (RectangleF Bounds, DesignPointerGesture Gesture)? Preview { get; set; }

    private bool CoversGroup(Rectangle area)
    {
        if (Marquee is { } box && Damage(box).IntersectsWith(area)) { return true; }
        for (int i = 0; i < Group.Length; i++)
        {
            if (Damage(GroupPreview?[i] ?? WindowBounds(Group[i])).IntersectsWith(area)) { return true; }
        }
        return false;
    }

    internal bool Covers(Rectangle area) =>
        CoversGroup(area) ||
        RevealCue is { } reveal && Damage(reveal).IntersectsWith(area) ||
        ToolboxModelPaint is { } model && model.Damage.IntersectsWith(area) ||
        (Owner as Window)?.ActiveDesignSurface?.ToolboxTreePaint?.Rows.Damage.IntersectsWith(area) == true ||
        ToolboxImagePaint is { } image && image.Damage.IntersectsWith(area) ||
        Hover is { } hover && hover != Owner && hover != Selection && IsOnPreview(Owner as Window, hover)
            && Damage(HoverBounds(hover)).IntersectsWith(area)
        || Selection is { } selected && selected != Owner && IsOnPreview(Owner as Window, selected)
            && Damage(SelectionBounds(selected)).IntersectsWith(area);

    internal RectangleF SelectionBounds(Control selected) =>
        GroupPreview is { Length: > 0 } group ? group[^1] :
        Preview is { Gesture.IsActive: true } preview ? preview.Bounds : ToolboxAwareBounds(selected);

    internal RectangleF ToolboxAwareBounds(Control control)
    {
        return ProjectedBounds(control, ToolboxModelPaint?.Reflow);
    }

    private RectangleF HoverBounds(Control control)
    {
        var move = (Owner as Window)?.ActiveDesignSurface?.MovePaint;
        return move is { Target.Dock: not Edges.None } ? ProjectedBounds(control, move.Value.Geometry) : ToolboxAwareBounds(control);
    }

    private static RectangleF ProjectedBounds(Control control, DesignMoveGeometry? geometry)
    {
        if (geometry is null || control.Surface is not { } surface) { return WindowBounds(control); }
        var bounds = geometry.Bounds(control);
        return new(LayoutRounding.LogicalEdge(bounds.X, surface.Scale), LayoutRounding.LogicalEdge(bounds.Y, surface.Scale),
            LayoutRounding.LogicalEdge(bounds.Width, surface.Scale), LayoutRounding.LogicalEdge(bounds.Height, surface.Scale));
    }

    internal Rectangle Damage(RectangleF bounds)
    {
        if (Owner is not { } owner) { return Rectangle.Empty; }
        var scale = owner.Surface?.Scale ?? 1f;
        var border = owner.EffectiveTheme.Metrics.BorderWidth;
        float extent = Math.Max(4 * border, _handleSeparation);
        bounds.Inflate(extent, extent);
        var left = LayoutRounding.PhysicalEdge(bounds.Left, scale);
        var top = LayoutRounding.PhysicalEdge(bounds.Top, scale);
        var right = LayoutRounding.PhysicalEdge(bounds.Right, scale);
        var bottom = LayoutRounding.PhysicalEdge(bounds.Bottom, scale);
        var surface = owner.PhysicalBounds;
        return Rectangle.FromLTRB(Math.Clamp(left, surface.Left, surface.Right), Math.Clamp(top, surface.Top, surface.Bottom),
            Math.Clamp(right, surface.Left, surface.Right), Math.Clamp(bottom, surface.Top, surface.Bottom));
    }

    public override SizeF Measure(SizeF available) => SizeF.Empty;

    public override void Arrange(RectangleF bounds) { }

    public override void Paint(in PaintContext context)
    {
        var color = context.Theme.Ring;
        float border = context.Theme.Metrics.BorderWidth;
        if (ToolboxImagePaint is { } image)
        {
            using var clip = context.Canvas.ClipPhysical(image.Clip);
            if (image.EmptyGroup is { } group) { group.PaintEmptyToolboxGroup(context.Canvas, image.Owner, image.Bounds); }
            else if (image.EmptyRadio is { } radio) { radio.PaintToolboxIndicator(context, image.Owner, image.Bounds); }
            else { PaintToolboxTextOrImage(image, context); }
        }
        PaintToolboxModel(context);
        for (int i = 0; i < Group.Length - 1; i++)
        {
            var item = Group[i];
            if (item.Parent is not { } parent || !IsOnPreview(Owner as Window, item)) { continue; }
            using var clip = context.Canvas.ClipPhysical(WindowFrame.ClipOf(parent));
            new Visuals.OutlineStroke(GroupPreview?[i] ?? WindowBounds(item), color, border).Paint(context.Canvas);
        }
        if (Marquee is { Width: > 0, Height: > 0 } box)
        {
            new Visuals.OutlineStroke(box, color, border).Paint(context.Canvas);
        }
        PrepareSelectionMarks(color, border).Paint(context.Canvas);
    }

    private SelectionMarks PrepareSelectionMarks(Color color, float border)
    {
        Visuals.RectangleFill revealFill = default;
        Visuals.OutlineStroke? revealStroke = null;
        if (RevealCue is { } reveal)
        {
            if (reveal.Width <= border || reveal.Height <= border) { revealFill = new(reveal, color); }
            else
            {
                reveal.Inflate(-border / 2, -border / 2);
                revealStroke = new(reveal, color, border);
            }
        }
        Visuals.OutlineStroke? hoverStroke = null;
        if (Hover is { } hover && hover != Owner && hover != Selection && IsOnPreview(Owner as Window, hover))
        {
            hoverStroke = new(HoverBounds(hover), color, border);
        }
        if (Selection is not { } selected || selected == Owner || !IsOnPreview(Owner as Window, selected))
        {
            return new(revealFill, revealStroke, hoverStroke, null, Edges.None, Edges.None, default);
        }

        var rectangle = SelectionBounds(selected);
        var selection = new Visuals.OutlineStroke(rectangle, color, border);
        return selected.Parent is { } parent
            ? new(revealFill, revealStroke, hoverStroke, selection, ResizeEdges, ResizeCandidates, WindowFrame.ClipOf(parent))
            : new(revealFill, revealStroke, hoverStroke, selection, Edges.None, Edges.None, default);
    }

    private readonly record struct SelectionMarks(Visuals.RectangleFill RevealFill, Visuals.OutlineStroke? RevealStroke,
        Visuals.OutlineStroke? Hover, Visuals.OutlineStroke? Selection, Edges HandleEdges, Edges Candidates, Rectangle HandleClip)
    {
        internal void Paint(Canvas canvas)
        {
            RevealFill.Paint(canvas);
            RevealStroke?.Paint(canvas);
            Hover?.Paint(canvas);
            if (Selection is not { } selection) { return; }
            selection.Paint(canvas);
            if (HandleClip.IsEmpty) { return; }
            using var clip = canvas.ClipPhysical(HandleClip);
            for (int corner = 0; corner < 4; corner++)
            {
                var edges = CornerEdges(corner);
                if ((edges & Candidates) == Edges.None) { continue; }
                var grip = HandleBounds(selection.Bounds, corner);
                if ((edges & HandleEdges) != Edges.None)
                {
                    new Visuals.RectangleFill(grip, selection.Ink).Paint(canvas);
                }
                else
                {
                    new Visuals.OutlineStroke(grip, selection.Ink, 1).Paint(canvas);
                }
            }
        }
    }

    internal Edges ResizeCornerAt(Control selected, PointF point)
    {
        if (!IsOnPreview(Owner as Window, selected) ||
            selected.Parent is not { } parent || selected.Surface is not { } surface ||
            WindowFrame.ClipOf(selected).IsEmpty)
        {
            return Edges.None;
        }

        var clip = WindowFrame.ClipOf(parent);
        float scale = surface.Scale;
        var hit = new Point((int)Math.Floor(point.X * scale), (int)Math.Floor(point.Y * scale));
        if (!clip.Contains(hit)) { return Edges.None; }

        var bounds = WindowBounds(selected);
        for (int corner = 0; corner < 4; corner++)
        {
            var edges = CornerEdges(corner);
            if ((edges & ResizeCandidates) == Edges.None) { continue; }
            var handle = HandleBounds(bounds, corner);
            var pixels = Rectangle.FromLTRB(LayoutRounding.PhysicalEdge(handle.Left, scale),
                LayoutRounding.PhysicalEdge(handle.Top, scale), LayoutRounding.PhysicalEdge(handle.Right, scale),
                LayoutRounding.PhysicalEdge(handle.Bottom, scale));
            if (pixels.Contains(hit))
            {
                return edges;
            }
        }
        return Edges.None;
    }

    private static Edges CornerEdges(int corner) => ((corner & 1) == 0 ? Edges.Left : Edges.Right) |
        ((corner & 2) == 0 ? Edges.Top : Edges.Bottom);

    private static RectangleF HandleBounds(RectangleF bounds, int corner)
    {
        float centerX = bounds.X + bounds.Width / 2;
        float centerY = bounds.Y + bounds.Height / 2;
        float x = (corner & 1) == 0
            ? Math.Min(bounds.Left, centerX - _handleSeparation / 2)
            : Math.Max(bounds.Right, centerX + _handleSeparation / 2);
        float y = (corner & 2) == 0
            ? Math.Min(bounds.Top, centerY - _handleSeparation / 2)
            : Math.Max(bounds.Bottom, centerY + _handleSeparation / 2);
        return new(x - _handleSize / 2, y - _handleSize / 2, _handleSize, _handleSize);
    }

    private static void PaintToolboxTextOrImage(ToolboxImageState image, in PaintContext context)
    {
        switch (image.TextSpecimen)
        {
            case Controls.Label label: label.PaintToolboxLabel(context, image.Owner, image.Bounds); break;
            case Controls.LinkLabel link: link.PaintToolboxLink(context, image.Owner, image.Bounds); break;
            case Controls.ToggleButton button: button.PaintToolboxButton(context, image.Owner, image.Bounds); break;
            default: context.Canvas.DrawImage(image.Image, image.Bounds); break;
        }
    }

    private void PaintToolboxModel(in PaintContext context)
    {
        if (ToolboxModelPaint is not { } model) { return; }
        using var clip = context.Canvas.ClipPhysical(model.Clip);
        if (model.Model is ContextMenuToolboxCue menu) { menu.Paint(context); }
        else if (model.Owner is Controls.MenuBar bar && model.Model is DesignerSession.ToolboxMenuTitlePaint title)
        {
            title.Specimen.PaintToolboxTitle(context, bar, model.Bounds, title.Hovered);
        }
        else if (model.Model is DesignerSession.ToolboxBarPartPaint { Segment: { } segment })
        {
            segment.PaintToolboxLabel(context, model.Owner, model.Bounds);
        }
        else if (model.Owner is Controls.TableView table && model.Model is Controls.TableColumn column)
        {
            table.PaintToolboxColumn(context.Canvas, model.Bounds, column);
        }
        else if (model.Owner is Controls.TabView tabView && model.Model is Controls.TabToolboxProjection tab)
        {
            tabView.DesignTabStrip.PaintAppend(context.Canvas, tab, DesignerSession.ToolboxPageCaption);
        }
        else if (model.Model is Controls.GridToolboxSlot cell)
        {
            context.Canvas.FillPhysicalRectangle(cell.Bounds, DesignerSession.GridCellToolboxFill);
        }
    }

    internal static bool IsOnPreview(Window? window, Control control) =>
        window is not null && ReferenceEquals(window.OwnSurface, control.Surface) && control.IsVisibleInTree;

    internal static RectangleF WindowBounds(Control control)
    {
        if (!control.HasExactDesignMoveOrigin && control.IsStockViewportMoveTarget)
        {
            return new RectangleF(control.WindowOrigin, control.Bounds.Size);
        }

        var rectangle = control.Bounds;
        for (var parent = control.Parent; parent is not (null or Window); parent = parent.Parent)
        {
            rectangle.Offset(parent.Bounds.Location);
        }
        return rectangle;
    }
}
