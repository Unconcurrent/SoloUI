using System.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private DesignMovePaint? _designMove;
    private Rectangle _designMoveSource;
    private Rectangle _designMoveDestination;
    private bool? _designMoveHover;
    private Control? _projectedChildHover;

    internal DesignMoveGeometry? CurrentMoveGeometry => _designMove?.Geometry;

    private bool PrepareDesignMove(SurfaceRoot window, float scale)
    {
        var previous = _designMove;
        var design = ReferenceEquals(window.Root, window.Owner) ? window.Owner.ActiveDesignSurface : null;
        design?.PrepareMovePaint?.Invoke();
        var move = design?.MovePaint ?? design?.ToolboxReflowPaint;
        if (move is { } candidate && candidate.Target.Surface != window) { move = null; }
        if (previous is null && move is null) { return false; }
        if (previous?.Geometry != move?.Geometry)
        {
            previous?.Geometry?.AddDamage(window);
            move?.Geometry?.AddDamage(window);
        }
        var source = move is { } active ? ClipOf(active.Target) : Rectangle.Empty;
        _designMove = move;
        var destination = move is { } presented ? DesignMoveClip(presented.Target) : Rectangle.Empty;
        UpdateMoveFootprint(window, previous, move, source, destination);
        if (move?.Geometry is { } geometry)
        {
            geometry.ForwardDamage(window);
        }
        else if (move is { } current && window.Damage.Intersects(current.Target.PhysicalBounds))
        {
            window.AddDamage(destination);
        }
        UpdateFocusRing(window, scale);
        return true;
    }

    private void UpdateMoveFootprint(SurfaceRoot window, DesignMovePaint? previous, DesignMovePaint? move,
        Rectangle source, Rectangle destination)
    {
        var childHover = move is { RebaseChildHover: true } row ? window.Router.ReadDesignMoveHit(row) : null;
        bool? hovered = ReadMoveHover(window, move, childHover);
        if (previous != move || source != _designMoveSource || destination != _designMoveDestination ||
            hovered != _designMoveHover || childHover != _projectedChildHover)
        {
            window.AddDamage(_designMoveSource);
            window.AddDamage(_designMoveDestination);
            window.AddDamage(source);
            window.AddDamage(destination);
            _designMoveSource = source;
            _designMoveDestination = destination;
        }
        _designMoveHover = hovered;
        _projectedChildHover = childHover;
    }

    private static bool? ReadMoveHover(SurfaceRoot window, DesignMovePaint? move, Control? childHover)
    {
        if (move is not { } candidate) { return null; }
        var target = candidate.Target;
        // Stock fields tint both the frame and owned controls along the ordinary hover path.
        if (candidate.Geometry?.EditorResize(target) is not null ||
            candidate.RebaseChildHover && target is Controls.TextField { UsesSettledEditorMove: true })
        {
            return childHover == target || childHover?.Parent == target;
        }
        return target.IsStockDesignButton() || candidate.Geometry is not null &&
            target is Controls.Slider { CanProjectResize: true } or Controls.LinkLabel
            ? window.Router.IsDesignMoveHit(candidate) : null;
    }

    private void UpdateFocusRing(SurfaceRoot window, float scale)
    {
        // The focus ring overflows its control, so its old and new areas are damage whenever it moves or changes.
        var ring = RingBounds(window, scale);
        // A viewport that changes around a control at rest changes the visible part alone.
        var visible = ring.IsEmpty || window.FocusedControl is not { } focused ? Rectangle.Empty : VisibleRing(focused, ring);
        if (ring == _ringBounds && visible == _visibleRing) { return; }
        window.AddDamage(_visibleRing);
        window.AddDamage(visible);
        _ringBounds = ring;
        _visibleRing = visible;
    }

    // The ring lies outside its control, so only the scrolling ancestors clip it and never an ordinary container.
    private Rectangle VisibleRing(Control focused, Rectangle ring)
    {
        for (var ancestor = focused.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is Controls.ScrollViewport or Controls.ItemView)
            {
                ring = Rectangle.Intersect(ring, PresentedScrollArea(ancestor));
            }
        }
        return ring;
    }

    // Headers and scroll bars keep their thickness while a design move shifts or resizes the control.
    private Rectangle PresentedScrollArea(Control control)
    {
        var (area, bounds, presented) = (control.ScrollCopyArea, control.PhysicalBounds, PresentedBounds(control));
        return Rectangle.FromLTRB(presented.Left + area.Left - bounds.Left, presented.Top + area.Top - bounds.Top,
            presented.Right + area.Right - bounds.Right, presented.Bottom + area.Bottom - bounds.Bottom);
    }

    private Rectangle PresentedBounds(Control control) =>
        _designMove?.Geometry?.Bounds(control) ?? Offset(control.PhysicalBounds, _designMove?.Shift(control) ?? Point.Empty);

    private Rectangle DesignMoveClip(Control control)
    {
        if (_designMove?.Geometry is { } geometry) { return geometry.Clip(control); }
        if (_designMove is not { } move || move.Shift(control) == Point.Empty) { return ClipOf(control); }
        var clip = Offset(control.PhysicalBounds, move.Offset);
        var shift = move.Offset;
        for (var current = control; current.Parent is { } ancestor; current = ancestor)
        {
            if (ReferenceEquals(current, move.Target)) { shift = Point.Empty; }
            clip = Rectangle.Intersect(clip, Offset(ancestor.PhysicalBounds, shift));
        }
        return clip;
    }

    private Rectangle DesignPaintBounds(Control control, ref Point shift)
    {
        if (_designMove?.Geometry is { } geometry)
        {
            var bounds = geometry.Bounds(control);
            shift = new Point(bounds.X - control.PhysicalBounds.X, bounds.Y - control.PhysicalBounds.Y);
            return bounds;
        }
        if (_designMove is { } move && ReferenceEquals(move.Target, control)) { shift = move.Offset; }
        return Offset(control.PhysicalBounds, shift);
    }

    private VisualState DesignMovePaintState(Control control)
    {
        var state = control.VisualState;
        if (state is not (VisualState.Default or VisualState.Hovered)) { return state; }
        if (_designMove is { RebaseChildHover: true } row && control.Parent == row.Target)
        {
            return control == _projectedChildHover ? VisualState.Hovered : VisualState.Default;
        }
        return _designMoveHover is bool hover && ReferenceEquals(control, _designMove?.Target)
            ? hover ? VisualState.Hovered : VisualState.Default : state;
    }

    private bool PaintProjectedLocal(Control control, in PaintContext context)
    {
        if (_designMove?.Geometry is not { } geometry) { return false; }
        var commands = geometry.LocalPaint(control);
        if (commands.IsEmpty) { return false; }
        var bounds = geometry.Bounds(control);
        float scale = context.Canvas.Scale;
        control.PaintFrameBackground(context, new(0, 0, LayoutRounding.LogicalEdge(bounds.Width, scale),
            LayoutRounding.LogicalEdge(bounds.Height, scale)));
        foreach (var command in commands)
        {
            if (command.Sequence is { } sequence) { context.Canvas.DrawSequence(sequence); }
            else if (command.Icon is { } icon) { context.Canvas.DrawIcon(icon, command.Bounds, command.Color); }
            else if (!command.Color.IsEmpty) { context.Canvas.FillRectangle(command.Bounds, command.Color); }
        }
        return true;
    }

    private bool PaintProjectedContent(Control control, in PaintContext context)
    {
        if (PaintProjectedViewport(control, context) || PaintProjectedGrid(control, context)) { return true; }
        if (_designMove?.Geometry?.EditorResize(control) is { } field &&
            context.Canvas.Text is { } fieldRenderer)
        {
            field.Owner.PaintEditorResize(context, fieldRenderer, field);
            return true;
        }
        if (control is Controls.FieldIcon icon && _designMove?.Geometry is { } editorGeometry &&
            editorGeometry.EditorResize(icon.Parent) is not null)
        {
            var device = editorGeometry.Bounds(icon).Size;
            float iconScale = context.Canvas.Scale;
            icon.PaintResize(context, new(LayoutRounding.LogicalEdge(device.Width, iconScale),
                LayoutRounding.LogicalEdge(device.Height, iconScale)));
            return true;
        }
        if (control is Controls.TabView or Controls.TabPage or Controls.StatusBar or Controls.MenuBar
            or Controls.MenuItem { Parent: Controls.MenuBar } &&
            PaintProjectedBackground(control, context, context.Canvas.Scale))
        {
            return true;
        }
        if (_designMove?.Geometry is not { } geometry ||
            control is not (Controls.Button or Controls.Label or Controls.TextBox or Controls.Slider or Controls.LinkLabel))
        {
            return false;
        }
        var pixels = geometry.Bounds(control).Size;
        if (pixels == control.PhysicalBounds.Size || TextRenderer is not { } renderer) { return false; }

        float scale = context.Canvas.Scale;
        var bounds = new RectangleF(0, 0, LayoutRounding.LogicalEdge(pixels.Width, scale),
            LayoutRounding.LogicalEdge(pixels.Height, scale));
        if (control is Controls.Slider { CanProjectResize: true } slider)
        {
            slider.PaintDesignResize(context, bounds);
            return true;
        }
        if (control is Controls.Button button && button.IsStockDesignButton())
        {
            button.PaintDesignMove(context, renderer, bounds);
            return true;
        }

        if (control is Controls.TextBox { HasStockDesignMoveLayout: true } editor)
        {
            editor.PaintDesignMove(context, renderer, bounds);
            return true;
        }

        var text = control switch
        {
            Controls.LinkLabel link => link.ResizeCaption,
            Controls.Label label when label.HasStockDesignMoveLayout || label.HasStockStatusSegmentLayout => label.MoveText,
            _ => null,
        };
        if (text is null)
        {
            return false;
        }
        control.PaintFrameBackground(context, bounds);
        var padding = control.Padding;
        var content = new RectangleF(padding.Left, padding.Top, MathF.Max(0, bounds.Width - padding.Horizontal),
            MathF.Max(0, bounds.Height - padding.Vertical));
        text.PaintDesignMove(control, context, renderer, content);
        return true;
    }

    private bool PaintProjectedLeaf(Control control, in PaintContext context)
    {
        if (_designMove?.Geometry is not { } geometry) { return false; }
        var pixels = geometry.Bounds(control).Size;
        var scale = context.Canvas.Scale;
        var bounds = new RectangleF(PointF.Empty, ProjectedLogicalSize(pixels, scale));
        if (control.Parent is Controls.ChartControl { CanProjectChart: true } parent &&
            geometry.Bounds(parent).Size is var chartSize && chartSize != parent.PhysicalBounds.Size &&
            parent.PaintResizeLegend(control, context, ProjectedLogicalSize(chartSize, scale), bounds)) { return true; }
        if (pixels == control.PhysicalBounds.Size) { return false; }
        var size = bounds.Size;
        if (control is Controls.ChoiceControl { CanProjectChoice: true } choice)
        {
            choice.PaintChoiceResize(context, size);
            return true;
        }
        if (control is Controls.GroupBox { CanProjectGroup: true } group)
        {
            group.PaintResize(context, bounds);
            return true;
        }
        if (control is Controls.ScrollBar { CanProjectStandaloneBar: true } bar)
        {
            bar.PaintStandaloneResize(context, size);
            return true;
        }
        if (control is Controls.Toolbar { CanProjectToolbar: true })
        {
            Controls.Toolbar.PaintResizeFace(context, bounds);
            return true;
        }
        if (control is Controls.VirtualItemsView { CanProjectEmptyViewport: true })
        {
            control.PaintFrameBackground(context, bounds);
            return true;
        }
        if (control is Controls.TitleBar { CanProjectCaption: true } titleBar)
        {
            titleBar.PaintCaptionResize(context, bounds);
            return true;
        }
        if (control is Controls.CaptionButton caption)
        {
            caption.PaintCaption(context, bounds);
            return true;
        }
        if (control is Controls.ChartControl { CanProjectChart: true } chart)
        {
            chart.PaintResize(context, bounds);
            return true;
        }
        if (!control.CanProjectComposedLeaf) { return false; }
        control.PaintProjectedLeaf(context, bounds);
        return true;
    }

    private static SizeF ProjectedLogicalSize(Size pixels, float scale) =>
        new(LayoutRounding.LogicalEdge(pixels.Width, scale), LayoutRounding.LogicalEdge(pixels.Height, scale));

    private bool PaintProjectedGrid(Control control, in PaintContext context)
    {
        if (control is not Controls.Grid grid || _designMove?.Geometry is not { } geometry ||
            geometry.GridSeparators(grid) is not { } tracks) { return false; }
        var device = geometry.Bounds(grid).Size;
        float scale = context.Canvas.Scale;
        var size = new SizeF(LayoutRounding.LogicalEdge(device.Width, scale), LayoutRounding.LogicalEdge(device.Height, scale));
        grid.PaintFrameBackground(context, new RectangleF(PointF.Empty, size));
        grid.PaintTrackSeparators(context, size, tracks);
        return true;
    }

    private bool HasFrameOverlay(Control control) =>
        control.CompositionIfAny?.HasVisualLayer(CompositionLayer.Overlay) == true ||
        _designMove?.Geometry?.EditorResize(control) is not null;

    private void PaintProjectedOverlay(Control control, in PaintContext context)
    {
        if (_designMove?.Geometry?.EditorResize(control) is { } paint)
        {
            if (control is Controls.TextArea area) { area.PaintEditorResizeGutter(context, paint); }
            else if (control is Controls.NumericBox) { Controls.NumericBox.PaintResizeRule(context, paint.Field); }
            return;
        }
        if (control is Controls.StatusBar { CanProjectStatus: true } status &&
            _designMove?.Geometry is { } geometry && geometry.Bounds(status).Size != status.PhysicalBounds.Size)
        {
            var size = geometry.Bounds(status).Size;
            var scale = context.Canvas.Scale;
            status.PaintResizeEdge(context, new(0, 0, LayoutRounding.LogicalEdge(size.Width, scale),
                LayoutRounding.LogicalEdge(size.Height, scale)));
            return;
        }
        if (control is Controls.TitleBar { CanProjectCaption: true } titleBar &&
            _designMove?.Geometry is { } captionGeometry && captionGeometry.Bounds(control).Size != control.PhysicalBounds.Size)
        {
            var size = captionGeometry.Bounds(control).Size;
            var scale = context.Canvas.Scale;
            titleBar.PaintCaptionRule(context, new(0, 0, LayoutRounding.LogicalEdge(size.Width, scale),
                LayoutRounding.LogicalEdge(size.Height, scale)));
            return;
        }
        control.PaintCompositionLayer(CompositionLayer.Overlay, context);
    }

    private bool PaintProjectedViewport(Control control, in PaintContext context)
    {
        if (_designMove?.Geometry is { ItemResize: { } item } itemGeometry && ReferenceEquals(control, item.Owner))
        {
            PaintItemResize(context, item, itemGeometry.Bounds(control).Size);
            return true;
        }
        if (control is Controls.ScrollBar bar && _designMove?.Geometry is { } scrollGeometry &&
            scrollGeometry.TryGetScrollThumb(bar, out var thumb))
        {
            var device = scrollGeometry.Bounds(bar).Size;
            float trackScale = context.Canvas.Scale;
            bar.PaintDesignTrack(context, new SizeF(LayoutRounding.LogicalEdge(device.Width, trackScale),
                LayoutRounding.LogicalEdge(device.Height, trackScale)), thumb);
            return true;
        }
        if (_designMove?.Geometry is { TabResize: { } tabs } tabGeometry && ReferenceEquals(control, tabs.Strip))
        {
            var device = tabGeometry.Bounds(control).Size;
            float stripScale = context.Canvas.Scale;
            tabs.Strip.PaintResize(context, new SizeF(LayoutRounding.LogicalEdge(device.Width, stripScale),
                LayoutRounding.LogicalEdge(device.Height, stripScale)), tabs.Offset);
            return true;
        }
        if (control is Controls.SplitterBar divider && _designMove?.Geometry is { } splitGeometry)
        {
            var device = splitGeometry.Bounds(control).Size;
            if (device != control.PhysicalBounds.Size)
            {
                float dividerScale = context.Canvas.Scale;
                divider.PaintDivider(context, new SizeF(LayoutRounding.LogicalEdge(device.Width, dividerScale),
                    LayoutRounding.LogicalEdge(device.Height, dividerScale)));
                return true;
            }
        }
        return false;
    }

    private static void PaintItemResize(in PaintContext context, Controls.ItemResizePaint item, Size device)
    {
        float scale = context.Canvas.Scale;
        var size = new SizeF(LayoutRounding.LogicalEdge(device.Width, scale), LayoutRounding.LogicalEdge(device.Height, scale));
        item.Owner.PaintFrameBackground(context, new RectangleF(PointF.Empty, size));
        item.Owner.PaintResizedRows(context, item, size);
        if (item.Owner is Controls.TableView table) { table.PaintResizedHeader(context, item, size); }
    }

    private bool PaintProjectedBackground(Control control, in PaintContext context, float scale)
    {
        if (_designMove?.Geometry is not { } geometry) { return false; }
        var bounds = geometry.Bounds(control);
        if (bounds.Size == control.PhysicalBounds.Size) { return false; }
        var local = new RectangleF(0, 0, LayoutRounding.LogicalEdge(bounds.Width, scale),
            LayoutRounding.LogicalEdge(bounds.Height, scale));
        if (control is Controls.MenuBar bar) { bar.PaintBarBackground(context, local); }
        else
        {
            control.PaintFrameBackground(context, local);
            if (control is Controls.MenuItem { Parent: Controls.MenuBar parent } item)
            {
                item.PaintLiveBarTitle(context, parent, local);
            }
        }
        return true;
    }

    private static Rectangle Offset(Rectangle rectangle, Point shift)
    {
        rectangle.Offset(shift);
        return rectangle;
    }
}
