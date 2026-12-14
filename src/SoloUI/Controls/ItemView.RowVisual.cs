using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <content>The prepared row content, row state fills and keyboard focus indicator.</content>
public abstract partial class ItemView
{
    private readonly Rows _preparedRows = new();
    private readonly PreparedRowMarks _preparedMarks = new();
    private RectangleF _preparedRowArea;
    private double _lastPreparedScroll = double.NaN;
    private double _scrollTurn = double.NaN;
    private int _preparedScrollDirection;

    internal override Rectangle ScrollCopyArea
    {
        get
        {
            var area = RowArea;
            var origin = PhysicalBounds.Location;
            var scale = (double)(Surface?.Scale ?? 1);
            return Rectangle.FromLTRB(
                origin.X + LayoutRounding.RoundPhysical(area.Left * scale),
                origin.Y + LayoutRounding.RoundPhysical(area.Top * scale),
                origin.X + LayoutRounding.RoundPhysical(area.Right * scale),
                origin.Y + LayoutRounding.RoundPhysical(area.Bottom * scale));
        }
    }

    internal override bool CanCopyScrollArea(Rectangle area)
    {
        if (!PaintTranslatesWithControl || !HasRowLayers()) { return false; }
        if (!HasOpaqueScrollBackdrop(BackColor, area)) { return false; }
        foreach (var child in Children)
        {
            if (child.Visible && child.PhysicalBounds.IntersectsWith(area)) { return false; }
        }
        return true;
    }

    private bool HasRowLayers()
    {
        if (CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is VisualPart part && !IsRowLayer(part)) { return false; }
            }
        }
        return true;
    }

    internal override void InvalidateFocusPaint()
    {
        if (!HasRowLayers() || !UsesBasePaint) { base.InvalidateFocusPaint(); return; }
        Invalidate(Affects.None);
        var area = RowArea;
        if (area.Width <= 0 || area.Height <= 0) { return; }
        var count = ItemCount;
        for (int index = FirstVisibleRow; index < count; index++)
        {
            var row = RowBounds(index, area);
            if (row.Top >= area.Bottom) { break; }
            if (index == FocusedIndex || IsSelected(index)) { InvalidateRegion(RectangleF.Intersect(row, area)); }
        }
        if (SuppressRowFocus || (uint)FocusedIndex < (uint)count) { return; }
        float band = EffectiveTheme.Metrics.FocusRingWidth;
        InvalidateRegion(new(area.Left, area.Top, area.Width, band));
        InvalidateRegion(new(area.Left, area.Bottom - band, area.Width, band));
        InvalidateRegion(new(area.Left, area.Top, band, area.Height));
        InvalidateRegion(new(area.Right - band, area.Top, band, area.Height));
    }

    private protected virtual bool SuppressRowFocus => false;

    private protected virtual bool IsRowLayer(VisualPart part) => part is RowVisual;

    internal override void RepairScroll(SurfaceRoot window, Rectangle overlap)
    {
        // With no current row the focus outline stays at the viewport edges. Restore the
        // fixed edges and erase the horizontal edge translated into the copied interior.
        if (!HasKeyboardFocus || SuppressRowFocus || (uint)FocusedIndex < (uint)ItemCount) { return; }
        var area = ScrollCopyArea;
        int band = Math.Min(area.Height, (int)Math.Ceiling(EffectiveTheme.Metrics.FocusRingWidth * window.Scale) + 1);
        window.AddDamage(new Rectangle(area.X, area.Y, area.Width, band));
        window.AddDamage(new Rectangle(area.X, area.Bottom - band, area.Width, band));
        int ghost = overlap.Top == area.Top ? overlap.Bottom - band : overlap.Top;
        window.AddDamage(Rectangle.Intersect(overlap, new Rectangle(area.X, ghost, area.Width, band)));
    }

    private protected abstract void PrepareRow(Rows rows, Theme theme, int index, RectangleF row, Color foreground);

    private protected virtual ToolboxTreePaint? ReadToolboxRowPaint() => null;

    private protected virtual void PrepareToolboxRow(Rows rows, Theme theme, ToolboxTreePaint paint, int row,
        RectangleF bounds, Color foreground) => PrepareRow(rows, theme, row, bounds, foreground);

    private protected virtual PreparedRowMarks.Artwork? PrepareRowArtwork(Theme theme, int index, in RectangleF row) => null;

    private protected static void AddRowText(Rows rows, Theme theme, string text, RectangleF cell, Color color, Alignment alignment)
    {
        var padding = theme.Metrics.FieldPadding;
        var bounds = new RectangleF(cell.X + padding, cell.Y, MathF.Max(0, cell.Width - (2 * padding)), cell.Height);
        rows.AddText(text, bounds, color, alignment);
    }

    private void PrepareRows(PreparationContext context, ItemResizePaint? resize = null)
    {
        if (!context.IsPainting) { return; }
        var toolbox = resize is null ? ReadToolboxRowPaint() : null;
        _preparedMarks.Clear();
        var completed = false;
        try
        {
            var theme = context.Theme;
            var foreground = RowForeground(theme);
            var area = _preparedRowArea = resize?.Rows ?? PaintedRowArea;
            int liveCount = resize?.Count ?? ItemCount;
            int count = liveCount + (toolbox.HasValue ? 1 : 0);
            double scroll = resize?.RowOffset ?? RenderedScroll;
            bool retainRecent = resize is null && toolbox is null && NearScrollReversal(scroll, area.Height);
            _preparedRows.Prepare(context, retainRecent);
            bool focused = HasKeyboardFocus;
            int hover = HoverRow;
            var (first, end, bottom) = PaintRowRange(resize, count, area, scroll, context.PaintDamage);
            for (int index = first; index < end; index++)
            {
                var row = RowBounds(index, area, scroll);
                if (row.Y >= bottom) { break; }
                if (toolbox is { } paint) { PrepareToolboxRow(_preparedRows, theme, paint, index, row, foreground); }
                else if (resize is { } candidate) { PrepareResizedRow(candidate, theme, index, row, foreground); }
                else { PrepareRow(_preparedRows, theme, index, row, foreground); }

                int live = toolbox?.Rows.LiveIndex(index) ?? index;
                PrepareRowMark(theme, foreground, live, in row, focused, hover);
            }

            if (focused && !SuppressRowFocus)
            {
                int index = toolbox?.Rows.ProjectedIndex(FocusedIndex) ?? FocusedIndex;
                var bounds = (uint)FocusedIndex >= (uint)liveCount ? area : RowBounds(index, area, scroll);
                if (area.IntersectsWith(bounds)) { _preparedMarks.SetFocus(in bounds, theme.Ring, theme.Metrics.FocusRingWidth); }
            }
            completed = true;
        }
        finally { if (!completed) { ClearPreparedRows(); } }
    }

    private bool NearScrollReversal(double scroll, float viewportHeight)
    {
        double previous = _lastPreparedScroll;
        _lastPreparedScroll = scroll;
        if (double.IsNaN(previous) || scroll == previous) { return false; }

        int direction = scroll > previous ? 1 : -1;
        if (_preparedScrollDirection != 0 && direction != _preparedScrollDirection)
        {
            _scrollTurn = previous;
        }
        _preparedScrollDirection = direction;

        // A forward traversal should recycle immediately. Keep a small neighborhood only once rows are revisited.
        return Math.Abs(scroll - _scrollTurn) <= 2 * (double)viewportHeight;
    }

    private void PrepareRowMark(Theme theme, Color foreground, int live, in RectangleF row, bool focused, int hover)
    {
        if (live < 0) { return; }
        Color fill = IsSelected(live) ? focused ? theme.Selection : theme.InactiveSelection
            : live == hover ? theme.StateColor(theme.Background, VisualState.Hovered) : Color.Empty;
        _preparedMarks.Add(in row, fill, PrepareRowArtwork(theme, live, in row), foreground);
    }

    private (int First, int End, float Bottom) PaintRowRange(ItemResizePaint? resize, int count, RectangleF area,
        double scroll, RectangleF damage)
    {
        var (first, end) = resize is { Prepared: { } cells } ? (cells.Band.FirstRow, cells.Band.EndRow)
            : (resize?.FirstRow ?? FirstVisibleRow, count);
        var clip = damage.Height > 0 ? RectangleF.Intersect(area, damage) : area;
        if (clip.Top > area.Top)
        {
            first = Math.Max(first, FirstRowAt(scroll + (clip.Top - area.Top), count) - 1);
            while (first < end && RowBounds(first, area, scroll).Bottom <= clip.Top) { first++; }
        }
        return (first, end, clip.Bottom);
    }

    private void PrepareResizedRow(ItemResizePaint paint, Theme theme, int index, RectangleF row, Color foreground)
    {
        if (this is TableView table) { table.PrepareResizeRow(_preparedRows, theme, paint, index, row, foreground); }
        else if (this is TreeView tree) { tree.PrepareResizeRow(_preparedRows, theme, index, row, foreground); }
    }

    internal void PaintResizedRows(in PaintContext context, ItemResizePaint paint, SizeF size)
    {
        PrepareRows(new(this, context.Theme, context.Font, context.Canvas.Scale, size,
            isPainting: true, paintTextRenderer: context.Canvas.Text), paint);
        PaintRows(context);
    }

    private void PaintRows(in PaintContext context)
    {
        try
        {
            using var clip = context.Canvas.Clip(_preparedRowArea);
            _preparedMarks.PaintContent(context);
            _preparedRows.Paint(context);
            _preparedMarks.PaintFocus(context);
        }
        finally { ClearPreparedRows(); }
    }

    private void ClearPreparedRows()
    {
        _preparedRows.Clear();
        _preparedMarks.Clear();
    }

    internal Color RowForeground(Theme theme) => theme.StateTextColor(ForeColor, VisualState);

    private protected virtual RectangleF PaintedRowArea => RowArea;

    private sealed class RowVisual(ItemView view) : VisualPart
    {
        protected override IReadOnlyList<ControlPart> Dependencies => [view._preparedRows];

        public override void Prepare(PreparationContext context) => view.PrepareRows(context);

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context) => view.PaintRows(context);
    }
}
