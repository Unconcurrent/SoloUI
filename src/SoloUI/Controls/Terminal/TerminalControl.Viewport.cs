using System.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private float CellScale => Surface?.Scale ?? 1;

    private int ColumnAt(float x) => TerminalCellFit.AtPixel(
        LayoutRounding.ContainingPixel(WindowOrigin.X + x, CellScale) - PhysicalBounds.Left, CellWidth, CellScale, _screen.Columns);

    private int RowAt(float y, float scrolledIntoRow = 0) =>
        RowAtPixel(LayoutRounding.ContainingPixel(WindowOrigin.Y + y, CellScale) - PhysicalBounds.Top, scrolledIntoRow);

    private int RowAtPixel(int y, float scrolledIntoRow) =>
        TerminalCellFit.AtPixel(y, CellHeight, CellScale, _screen.TimelineLength, scrolledIntoRow);

    private readonly TerminalHistoryBar _historyBar = new();
    private readonly Scroll _viewport;
    private int _viewportHistory;
    private static readonly TerminalRow _resizePaddingRow = new(0);
    private long _viewportBase;
    private ReadingPosition _primaryView;
    private ReadingAnchor? _readingAnchor;
    private bool _restoringAfterOutput;

    internal int ScrollOffset => ReadPosition(CellHeight).Rows;
    private bool AtLiveEnd => _viewport.Offset.Y == _viewport.Travel.Height;

    private readonly record struct ReadingPosition(int Rows, float IntoRow);
    private readonly record struct ReadingAnchor(long Row, float IntoRow);

    private int VisibleTimelineStart(ReadingPosition position) => _viewportHistory - position.Rows;

    private TerminalRow ProjectionRow(int index) => index < 0 ? _resizePaddingRow : _screen.TimelineRow(index);

    private void ViewportMoved()
    {
        if (!_restoringAfterOutput) { _readingAnchor = null; }
        if (_heldGrid is not null) { ReleaseSynchronizedOutput(); }
        else
        {
            RefreshHoveredLink();
            if (!QueueViewportScroll()) { RefreshViewportPixels(); }
        }
    }

    private ReadingPosition ReadPosition(float cellHeight)
    {
        if (AtLiveEnd) { return default; }
        if (_readingAnchor is { } anchor)
        {
            int logicalFirst = (int)Math.Clamp(anchor.Row - _viewportBase, 0, _viewportHistory);
            return new(_viewportHistory - logicalFirst, anchor.IntoRow);
        }
        float offset = _viewport.Offset.Y;
        int first = Math.Min(Math.Max(0, _viewportHistory), (int)(offset / cellHeight));
        return new(_viewportHistory - first, MathF.Max(0, offset - first * cellHeight));
    }

    private void RestorePosition(ReadingPosition position)
    {
        if (position.Rows <= 0) { ScrollEnd(); }
        else { SetViewportOffset((_viewportHistory - position.Rows) * CellHeight + position.IntoRow); }
    }

    private RectangleF ArrangeHistoryBar(RectangleF area, out Size? cells)
    {
        bool overlay = Surface?.Host?.Application.PlatformIfAny?.PreferOverlayScrollBars == true;
        _historyBar.Overlay = overlay;
        float width = Math.Min(overlay ? TerminalHistoryBar.OverlayWidth : EffectiveTheme.Metrics.ScrollBarSize, area.Width);
        cells = null;
        if (FitWholeCells)
        {
            float scale = Surface?.Scale ?? 1;
            float minimum = overlay ? 0 : Math.Min(area.Width, LayoutRounding.CeilingSize(width, scale));
            var columns = TerminalCellFit.Within(area.Width - minimum, CellWidth, scale, 2048);
            var rows = TerminalCellFit.Within(area.Height, CellHeight, scale, 512);
            cells = new Size(columns.Count, rows.Count);
            float left = overlay ? area.Right - width : area.Left + columns.Extent;
            _historyBar.ArrangeExact(RectangleF.FromLTRB(left, area.Top, area.Right, area.Top + rows.Extent));
            return new RectangleF(area.Location, new SizeF(columns.Extent, rows.Extent));
        }
        if (overlay)
        {
            _historyBar.ArrangeExact(new RectangleF(area.Right - width, area.Top, width, area.Height));
            return area;
        }
        _historyBar.Arrange(new RectangleF(area.Right - width, area.Top, width, area.Height));
        return RectangleF.FromLTRB(area.Left, area.Top, _historyBar.Bounds.Left, area.Bottom);
    }

    private void ConfigureViewport()
    {
        if (!_restoringAfterOutput) { _readingAnchor = null; }
        _viewportHistory = _screen.LiveViewportStart;
        _viewportBase = TimelineBase;
        var area = GridBounds.Size;
        _viewport.Configure(new SizeF(area.Width, area.Height + Math.Max(0, _viewportHistory) * CellHeight), area);
    }

    private void UpdateViewport()
    {
        _screen.UpdateLiveViewportStart();
        long evicted = TimelineBase - _viewportBase;
        if (_viewportHistory == _screen.LiveViewportStart && evicted == 0) { return; }
        bool follow = AtLiveEnd;
        var reading = ReadPosition(CellHeight);
        var anchor = new ReadingAnchor(_viewportBase + _viewportHistory - reading.Rows, reading.IntoRow);
        _restoringAfterOutput = true;
        try
        {
            ConfigureViewport();
            if (follow) { ScrollEnd(); }
            else if (anchor.Row < _viewportBase) { ScrollHome(); }
            else
            {
                // Scroll snaps its thumb to physical pixels. Keep this row's painted subrow offset across evictions.
                _readingAnchor = anchor;
                _viewport.SetOffset(new PointF(0, (float)((anchor.Row - _viewportBase) * (double)CellHeight + anchor.IntoRow)));
            }
        }
        finally { _restoringAfterOutput = false; }
    }

    private void SwitchBuffer(bool alternate)
    {
        EndSelectionGesture();
        Surface?.Router.ResolveCursor();
        if (_heldGrid is not null) { return; }
        _find?.TimelineChanged(rebuilt: true);
        if (alternate) { _primaryView = ReadPosition(CellHeight); }
        ConfigureViewport();
        if (!alternate)
        {
            RestorePosition(_primaryView);
            _primaryView = default;
        }
    }

    private void SetViewportOffset(float offset)
    {
        bool anchored = _readingAnchor is not null;
        _readingAnchor = null;
        _viewport.SetOffset(new PointF(0, offset));
        if (anchored) { RefreshHoveredLink(); RefreshViewportPixels(); }
    }

    internal void ScrollHome() => SetViewportOffset(0);

    internal void ScrollEnd() => SetViewportOffset(_viewport.Travel.Height);

    internal void ScrollToBoundary(bool end)
    {
        ReleaseSynchronizedOutput();
        _historyBar.Reveal();
        SetViewportOffset(end ? _viewport.Travel.Height : 0);
    }

    internal void ScrollPage(int direction)
    {
        _historyBar.Reveal();
        SetViewportOffset(_viewport.Offset.Y - direction * GridBounds.Height);
    }

    private void RevealRow(int row, bool atTop)
    {
        var position = ReadPosition(CellHeight);
        int first = VisibleTimelineStart(position);
        float top = (row - first) * CellHeight - position.IntoRow;
        if (atTop || top < 0)
        {
            RestorePosition(new ReadingPosition(_viewportHistory - row, 0));
        }
        else if (top + CellHeight > GridBounds.Height)
        {
            SetViewportOffset(_viewport.Offset.Y + top + CellHeight - GridBounds.Height);
        }
    }
}
