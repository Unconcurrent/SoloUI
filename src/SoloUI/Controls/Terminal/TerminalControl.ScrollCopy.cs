using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private ScrollPaint? _paintedScroll, _scrollCopyTarget;
    private (TextRenderer Renderer, long Generation, Theme Theme, Font Font, float Width, float Scale,
        TextRenderer.PrintableAsciiRaster? Raster)? _scrollText;
    private StripGlyph[]? _stripGlyphs;
    private int _stripGlyphOriginX;
    private RowRaster[]? _scrollRows;
    private readonly List<double> _scrollBaselines = [];

    private bool? _stockGrid;

    /// <summary>Whether terminal history can move by copying whole rows of the standard cell grid.</summary>
    /// <remarks>Inherited painters qualify automatically. Override only when custom painting preserves
    /// the standard cell pixels and background throughout the grid.</remarks>
    protected virtual bool UsesStockGridPainter => _stockGrid ??=
        ((PaintCallback)OnPaint).Method.DeclaringType == typeof(TerminalControl) &&
        ((PaintCallback)OnPaintBackground).Method.DeclaringType == typeof(TerminalControl);

    internal Rectangle ScrollPaintViewport => Rectangle.Intersect(WindowFrame.ClipOf(this),
        ProjectChildDeviceBounds(GridBounds));

    internal override Rectangle ScrollCopyArea
    {
        get
        {
            var area = ProjectChildDeviceBounds(GridBounds);
            if (_historyBar.Overlay)
            {
                // The overlay stays stationary as the terminal's rows move.
                area.Width = Math.Clamp(_historyBar.PhysicalBounds.Left - area.Left, 0, area.Width);
            }
            return area;
        }
    }

    private static readonly bool _forceScrollRepaint =
        Environment.GetEnvironmentVariable("SOLOUI_TERMINAL_FORCE_FULL_SCROLL") == "1";
    private List<ScrollRow> _paintedRows = [], _stagedRows = [];
    private ScrollPaint? _stagedScroll;
    internal bool ForceViewportRepaint { get; set; }

    private bool QueueViewportScroll()
    {
        if (_forceScrollRepaint || ForceViewportRepaint || _refreshingOutput || _paintedScroll is null ||
            Surface is not { } surface || !IsVisibleInTree ||
            !surface.RecordScroll(this, Point.Empty, CellScale, terminal: true)) { return false; }

        _gridSnapshotValid = false;
        return true;
    }

    private void RememberScrollPaint(in PaintContext context)
    {
        _scrollCopyTarget = null;
        Surface?.Host?.Frame.RecordTerminalScrollPaint(context.Canvas, this);
    }

    internal void StageScrollPaint(int generation, int epoch)
    {
        _stagedRows.Clear();
        _stagedScroll = ReadScrollPaint(generation, epoch);
        if (_stagedScroll is not { } state) { return; }
        for (int index = 0; index < state.Count; index++)
        {
            _stagedRows.Add(ReadScrollRow(state.First + index));
        }
    }

    internal void CommitScrollPaint()
    {
        _paintedScroll = _stagedScroll;
        (_paintedRows, _stagedRows) = (_stagedRows, _paintedRows);
        _stagedRows.Clear();
    }

    private void ForgetScrollPaint()
    {
        _paintedScroll = null;
        _scrollCopyTarget = null;
        _paintedRows.Clear();
    }

    private ScrollPaint? ReadScrollPaint(int generation, int epoch)
    {
        if (_forceScrollRepaint || ForceViewportRepaint || !UsesStockGridPainter || _viewportHistory <= 0 ||
            Surface?.TextRenderer is not { } renderer || _heldGrid is not null || !GridBounds.Location.IsEmpty ||
            DefaultBackgroundOpacityPercent != 100 || TerminalBackground.A != 255 || HasVisualComposition) { return null; }

        var area = ScrollCopyArea;
        if (area.Width <= 0 || area.Height <= 0 || area.Location != PhysicalBounds.Location ||
            !WindowFrame.ClipOf(this).Contains(area)) { return null; }
        var find = Rectangle.Empty;
        foreach (var child in Children)
        {
            if (!child.Visible || !child.PhysicalBounds.IntersectsWith(area)) { continue; }
            if (child != _find) { return null; }
            find = Rectangle.Intersect(area, child.PhysicalBounds);
        }

        var gradient = ActiveBackgroundGradient?.Resolve(LocalBounds);
        if (!HasUniformOpaqueScanlines(gradient)) { return null; }
        var caret = OutputCaretDamage() is { } caretBounds
            ? Rectangle.Intersect(area, ProjectChildDeviceBounds(caretBounds)) : Rectangle.Empty;
        var position = ReadPosition(CellHeight);
        int first = VisibleTimelineStart(position);
        int count = Math.Min(_screen.TimelineLength - first, RowAtPixel(area.Height - 1, position.IntoRow) + 2);
        return new(renderer, renderer.FontGeneration, EffectiveTheme, TerminalBackground, TerminalForeground, _fonts[0], CellWidth,
            CellHeight, CellScale, area, Attachment, _screen.Columns, PaintColors, gradient, generation, epoch, _screen.IsAlternate,
            TimelineBase + first, count, position.IntoRow, caret, find);
    }

    private static bool HasUniformOpaqueScanlines(LinearGradient? gradient) =>
        gradient is not { } brush || brush.StartColor.A == 255 && brush.EndColor.A == 255 && brush.Start.X == brush.End.X;

    private ScrollRow ReadScrollRow(long absolute)
    {
        int index = (int)(absolute - TimelineBase);
        var row = ProjectionRow(index);
        bool overlay = IsHighlighted(row) || _find?.HasMarksInRow(index) == true ||
            HoverForRow(absolute) != default || FindCopiedRow(row, index) != default;
        return new(row, row.Revision, overlay);
    }

    internal bool TryPlanViewportScroll(int generation, int epoch, DamageRegion pending, DamageRegion repair, out Point offset)
    {
        offset = Point.Empty;
        _scrollCopyTarget = null;
        if (_paintedScroll is not { } old || ReadScrollPaint(generation, epoch) is not { } next ||
            old with { First = next.First, Count = next.Count, IntoRow = next.IntoRow, Caret = next.Caret, Find = next.Find } != next)
        {
            return false;
        }

        double delta = ((old.First - next.First) * (double)next.Height + old.IntoRow - next.IntoRow) * next.Scale;
        if (Math.Abs(delta) >= next.Area.Height) { return false; }
        int move = LayoutRounding.RoundPhysical(delta);
        if (move == 0 || Math.Abs(move) >= next.Area.Height) { return false; }

        var area = next.Area;
        var overlap = Rectangle.Intersect(area, new Rectangle(area.X, area.Y + move, area.Width, area.Height));
        foreach (var rectangle in pending.Rectangles.Span)
        {
            RepairRectangle(rectangle, overlap, 0, repair);
            RepairRectangle(Rectangle.Intersect(rectangle, area), overlap, move, repair);
        }
        RepairRectangle(old.Find, overlap, move, repair);
        RepairRectangle(old.Caret, overlap, move, repair);
        RepairRectangle(next.Find, overlap, 0, repair);
        RepairRectangle(next.Caret, overlap, 0, repair);
        RepairBackground(in next, overlap, move, repair);
        RepairRows(in old, in next, overlap, move, repair);

        long retained = (long)overlap.Width * overlap.Height;
        foreach (var rectangle in repair.Rectangles.Span)
        {
            var cut = Rectangle.Intersect(rectangle, overlap);
            if (cut.Width > 0 && cut.Height > 0) { retained -= (long)cut.Width * cut.Height; }
        }
        if (retained <= 0) { return false; }
        offset = new(0, move);
        if (ScrollFrameTrace.Log.IsEnabled())
        {
            ScrollFrameTrace.Log.TerminalMove(move, (long)overlap.Width * overlap.Height, retained);
        }
        if (repair.IsEmpty && next.Caret.IsEmpty && next.Find.IsEmpty) { _scrollCopyTarget = next; }
        return true;
    }

    private static void RepairRectangle(Rectangle box, Rectangle overlap, int move, DamageRegion repair)
    {
        if (box.Width <= 0 || box.Height <= 0) { return; }
        box.Offset(0, move);
        repair.Add(Rectangle.Intersect(box, overlap));
    }

    private static void RepairBackground(in ScrollPaint state, Rectangle overlap, int move, DamageRegion repair)
    {
        if (state.Gradient is not { } brush) { return; }
        var sampler = new GradientSampler(brush, new(state.Area.Left, state.Area.Top), state.Scale);
        int start = -1;
        for (int y = overlap.Top; y < overlap.Bottom; y++)
        {
            bool mismatch = sampler.At(overlap.Left, y - move) != sampler.At(overlap.Left, y);
            if (mismatch && start < 0) { start = y; }
            if (mismatch || start < 0) { continue; }
            repair.Add(Rectangle.FromLTRB(overlap.Left, start, overlap.Right, y));
            start = -1;
        }
        if (start >= 0) { repair.Add(Rectangle.FromLTRB(overlap.Left, start, overlap.Right, overlap.Bottom)); }
    }

    private void RepairRows(in ScrollPaint old, in ScrollPaint next, Rectangle overlap, int move, DamageRegion repair)
    {
        var text = _scrollText;
        if (text is null || text.Value.Renderer != next.Renderer || text.Value.Generation != next.FontGeneration ||
            text.Value.Theme != next.Theme || text.Value.Font != next.Font || text.Value.Width != next.Width ||
            text.Value.Scale != next.Scale)
        {
            text = (next.Renderer, next.FontGeneration, next.Theme, next.Font, next.Width, next.Scale,
                next.Renderer.PreparePrintableAsciiRaster(next.Font, next.Width));
            _scrollText = text;
            _stripGlyphs = null;
            _scrollRows = null;
        }

        long first = Math.Min(old.First, next.First), end = Math.Max(old.First + old.Count, next.First + next.Count);
        for (long row = first; row < end; row++)
        {
            int before = (int)(row - old.First), after = (int)(row - next.First);
            float source = RowEdge(before, old.IntoRow), sourceBottom = RowEdge(before + 1, old.IntoRow);
            float destination = RowEdge(after, next.IntoRow), destinationBottom = RowEdge(after + 1, next.IntoRow);
            var former = CopiedRowSpan(in old, before, source, sourceBottom, move, overlap);
            var current = CopiedRowSpan(in next, after, destination, destinationBottom, 0, overlap);
            if (former == default && current == default) { continue; }
            if (former == current && _paintedRows[before] is { Overlay: false } stamp &&
                ReadScrollRow(row) is { Overlay: false } nextStamp && stamp == nextStamp)
            {
                var geometry = new RowTranslation(source, sourceBottom, destination, destinationBottom, next.Scale, next.Area.Top, move);
                if (CanTranslateRow((int)(row - TimelineBase), in geometry, in next, text.Value.Raster)) { continue; }
            }

            AddRowRepair(former, overlap, repair);
            AddRowRepair(current, overlap, repair);
        }
    }

    private static void AddRowRepair((int Top, int Bottom) span, Rectangle overlap, DamageRegion repair)
    {
        if (span.Top < span.Bottom) { repair.Add(Rectangle.FromLTRB(overlap.Left, span.Top, overlap.Right, span.Bottom)); }
    }

    private static (int Top, int Bottom) CopiedRowSpan(in ScrollPaint state, int index, float top, float bottom, int move,
        Rectangle overlap)
    {
        if ((uint)index >= (uint)state.Count) { return default; }

        // Fitted clips use top plus extent. Cell backgrounds and shapes use the independently snapped next edge.
        int start = LayoutRounding.RoundPhysical((double)top * state.Scale + state.Area.Top);
        int end = LayoutRounding.RoundPhysical(Math.Max(LayoutRounding.TranslatedEdge(top, state.Height, state.Scale, state.Area.Top),
            LayoutRounding.TranslatedEdge(bottom, 0, state.Scale, state.Area.Top)));
        start = Math.Max(overlap.Top, start + move);
        end = Math.Min(overlap.Bottom, end + move);
        return start < end ? (start, end) : default;
    }

    private ScrollPaint? ReadPlainStrip(Rectangle damage) =>
        damage.Height < CellHeight * CellScale && _screen.SelectionEpoch == 0 && _copyFlash is null &&
        _hoveredLink is null && _find is not { Visible: true } ? _scrollCopyTarget : null;

    private bool TryPaintPlainStrip(TerminalRow row, (int First, int End) columns, float top, Rectangle damage,
        in ScrollPaint target, in PaintContext context)
    {
        if (_scrollText?.Raster is not { } raster || !row.CanPaintAsciiStrip) { return false; }

        int baseline = (int)TextRenderer.SnapGlyphBaseline((top + raster.Baseline) * target.Scale + target.Area.Top);
        int first = damage.Top - baseline, last = damage.Bottom - baseline;
        if (_stripGlyphs is null || target.Area.X != _stripGlyphOriginX)
        {
            _stripGlyphs ??= new StripGlyph[2048];
            Array.Clear(_stripGlyphs);
            _stripGlyphOriginX = target.Area.X;
        }
        int end = Math.Min(row.Cells.Length, columns.End);
        for (int column = columns.First; column < end; column++)
        {
            if (row.Cells[column].Text is not { } value) { continue; }
            var ink = raster.Ink[value[0] - ' '];
            if (ink.Top < ink.Bottom && ink.Top < last && ink.Bottom > first)
            {
                var bounds = CellPaintBox(column, 1, top);
                int key = (column * ('~' - ' ' + 1)) + (value[0] - ' ') + 1;
                // High bits of the multiplicative hash spread adjacent columns and characters across 2048 slots.
                int slot = (int)(unchecked((uint)key * 2654435761u) >> 21);
                ref var cached = ref _stripGlyphs[slot];
                if (cached.Key != key &&
                    target.Renderer.TryPrepareFittedStripGlyph(context.Canvas, value, target.Font, bounds, out var glyph))
                {
                    cached = new(key, glyph);
                }
                if (cached.Key == key) { target.Renderer.DrawFittedStripGlyph(context.Canvas, cached.Glyph, bounds, target.Foreground); }
                else { context.Canvas.DrawStringFitted(value, target.Font, bounds, target.Foreground); }
            }
        }
        return true;
    }

    private readonly record struct StripGlyph(int Key, TextRenderer.FittedStripGlyph Glyph);

    private readonly record struct ScrollRow(TerminalRow Row, ulong Revision, bool Overlay);

    private readonly record struct ScrollPaint(TextRenderer Renderer, long FontGeneration, Theme Theme, Color Background,
        Color Foreground, Font Font, float Width, float Height, float Scale, Rectangle Area, int Attachment, int Columns,
        Dictionary<int, Color> Palette, LinearGradient? Gradient, int Generation, int FrameEpoch, bool Alternate,
        long First, int Count, float IntoRow, Rectangle Caret, Rectangle Find);
}
