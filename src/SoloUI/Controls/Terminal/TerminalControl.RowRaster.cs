using SoloUI.Text;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private const int _scrollRowSlots = 1024;

    [Flags]
    private enum RowPaint
    {
        None = 0,
        Underline = 1,
        Strike = 2,
        Shade = 4,
        Dots = 8,
    }

    private readonly record struct RowTranslation(float Source, float SourceBottom, float Destination, float DestinationBottom,
        float Scale, int Origin, int Move)
    {
        internal bool Edge(float source, float destination, double extent = 0) =>
            LayoutRounding.RoundPhysical(LayoutRounding.TranslatedEdge(source, extent, Scale, Origin)) + Move ==
            LayoutRounding.RoundPhysical(LayoutRounding.TranslatedEdge(destination, extent, Scale, Origin));

        internal bool Baseline(double offset) =>
            TextRenderer.SnapGlyphBaseline(LayoutRounding.AddPhysical((Source + offset) * Scale, Origin)) + Move ==
            TextRenderer.SnapGlyphBaseline(LayoutRounding.AddPhysical((Destination + offset) * Scale, Origin));
    }

    private readonly record struct RowRaster(TerminalRow Row, ulong Revision, RowPaint Paint, double[] Baselines);

    private bool CanTranslateRow(int index, in RowTranslation geometry, in ScrollPaint state, TextRenderer.PrintableAsciiRaster? ascii)
    {
        var row = _screen.TimelineRow(index);
        if (ascii is not null && row.CanPaintAsciiStrip) { return geometry.Baseline(ascii.Baseline); }
        if (!geometry.Edge(geometry.Source, geometry.Destination) ||
            !geometry.Edge(geometry.SourceBottom, geometry.DestinationBottom) ||
            !geometry.Edge(geometry.Source, geometry.Destination, state.Height)) { return false; }

        var rows = _scrollRows ??= new RowRaster[_scrollRowSlots];
        ref var raster = ref rows[index & (_scrollRowSlots - 1)];
        if (raster.Row != row || raster.Revision != row.Revision) { raster = ReadRowRaster(row, in state); }
        return PaintTranslates(raster.Paint, in geometry, in state) && BaselinesTranslate(raster.Baselines, in geometry);
    }

    private static bool BaselinesTranslate(double[] baselines, in RowTranslation geometry)
    {
        foreach (double baseline in baselines)
        {
            if (!geometry.Baseline(baseline)) { return false; }
        }
        return true;
    }

    private static bool PaintTranslates(RowPaint paint, in RowTranslation geometry, in ScrollPaint state)
    {
        // Shade samples the viewport lattice. The other primitives derive their phase from the row.
        if ((paint & RowPaint.Shade) != 0 && geometry.Move % 4 != 0) { return false; }
        if ((paint & RowPaint.Underline) != 0 &&
            !FillTranslates(SingleUnderlineTop(geometry.Source, state.Height),
                SingleUnderlineTop(geometry.Destination, state.Height), in geometry)) { return false; }
        if ((paint & RowPaint.Strike) != 0 &&
            !FillTranslates(StrikeTop(geometry.Source, state.Height), StrikeTop(geometry.Destination, state.Height), in geometry))
        {
            return false;
        }
        return (paint & RowPaint.Dots) == 0 || TerminalBrailleDrawing.DotsTranslate(state.Width, state.Height,
            geometry.Source, geometry.Destination, geometry.Scale, geometry.Origin, geometry.Move);
    }

    private static bool FillTranslates(float source, float destination, in RowTranslation geometry) =>
        geometry.Edge(source, destination) && geometry.Edge(source, destination, 1);

    private RowRaster ReadRowRaster(TerminalRow row, in ScrollPaint state)
    {
        RowPaint paint = RowPaint.None;
        _scrollBaselines.Clear();
        foreach (ref readonly var cell in row.Cells.AsSpan(0, Math.Min(row.Used, state.Columns)))
        {
            if (cell is { Continuation: true } || cell.Text is not { } text) { continue; }
            var style = cell.Style;
            if ((style.Effects & CellEffects.Hidden) != 0) { continue; }
            if ((style.Effects & CellEffects.Underline) != 0 && style.Underline.Kind is UnderlineKind.None or UnderlineKind.Single)
            {
                paint |= RowPaint.Underline;
            }
            if ((style.Effects & CellEffects.Strike) != 0) { paint |= RowPaint.Strike; }
            int width = Math.Max((int)cell.Width, 1);
            if (width == 1)
            {
                if (TerminalCellRaster.IsShade(text)) { paint |= RowPaint.Shade; continue; }
                if (TerminalCellRaster.IsFill(text) || TerminalBoxDrawing.Supports(text)) { continue; }
                if (TerminalBrailleDrawing.Supports(text) && TerminalBrailleDrawing.Pitch(state.Width, state.Height, state.Scale) >= 1)
                {
                    paint |= RowPaint.Dots;
                    continue;
                }
            }
            state.Renderer.CollectFittedBaselines(text, CellFont(style.Effects), state.Width * width, _scrollBaselines);
        }

        return new(row, row.Revision, paint, _scrollBaselines.ToArray());
    }
}
