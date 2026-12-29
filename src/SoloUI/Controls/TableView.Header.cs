using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <content>
/// The header: column titles in SmallFont semibold on Card, a Border line below and between columns, and the sorted
/// column's chevron, with a permanent slot in sortable columns. Dragging within 3 of a column's end line resizes it.
/// Double click there to fit visible content. The remaining sortable area uses the hand cursor and toggles the sort.
/// </content>
public partial class TableView
{
    private const float _resizeReach = 3;

    private readonly PressTracker _headerPress = new();
    private readonly Rows _preparedHeaders = new();
    private readonly List<HeaderMark> _headerMarks = new();
    private RectangleF _preparedHeaderClip;
    private Font? _headerSource;
    private Font? _headerFont;
    private TableColumn? _resizing;
    private TableColumn? _fittedColumn;
    private float _resizeGrab;
    private float _resizeInitial;
    private TableColumn? _pressedColumn;
    private PointerButton _pressedButton;

    private void PrepareHeaders(in PreparationContext context, ItemResizePaint? resize = null)
    {
        if (!context.IsPainting) { return; }
        ClearPreparedHeader();
        var projection = ActiveToolboxColumns;
        if (_columns.Count == 0 && projection is null) { return; }

        _preparedHeaders.Prepare(context);
        var completed = false;
        try
        {
            var theme = context.Theme;
            var line = theme.Metrics.BorderWidth;
            var font = HeaderFont(theme);
            var focus = KeyboardHeader;
            float width = (resize?.Rows ?? projection?.Viewport.Rows ?? RowArea).Width;
            _preparedHeaderClip = new(0, 0, width, _headerHeight);
            _headerMarks.Add(new(_preparedHeaderClip, theme.Card));
            _headerMarks.Add(new(new(0, _headerHeight - line, width, line), theme.Border));

            if (resize is { } candidate)
            {
                for (int slot = candidate.FirstColumn; slot < candidate.EndColumn; slot++)
                {
                    int index = _drawableColumns[slot];
                    Prepare(_columns[index], ResizeColumnStart(candidate, index));
                }
            }
            else if (projection is not null)
            {
                foreach (var column in projection.Columns) { Prepare(column.Column, column.Left); }
            }
            else
            {
                for (int slot = _columnViewport.First; slot < _columnViewport.End; slot++)
                {
                    int index = _drawableColumns[slot];
                    Prepare(_columns[index], ColumnStart(index));
                }
            }
            completed = true;

            void Prepare(TableColumn column, float left)
            {
                var cell = new RectangleF(left, 0, column.Width, _headerHeight - line);
                var text = HeaderContent(cell, column, theme.Metrics, out var indicator, out var glyph);
                if (column.HeaderIcon is { } icon && glyph.Width > 0) _headerMarks.Add(new(glyph, theme.Foreground, icon));
                _headerMarks.Add(new(new(cell.Right - line, 0, line, cell.Height), theme.Border));
                if (HasSortIndicator(column)) { PrepareSortIndicator(in indicator, theme.MutedForeground); }
                if (column == focus) { PrepareHeaderFocus(in cell, line, theme.Ring); }
                _preparedHeaders.AddText(column.Header, text, theme.Foreground, column.Alignment, font, TextTrimming.CharacterEllipsis);
            }
        }
        finally { if (!completed) { ClearPreparedHeader(); } }
    }

    internal void PaintResizedHeader(in PaintContext context, ItemResizePaint paint, SizeF size)
    {
        PrepareHeaders(new(this, context.Theme, context.Font, context.Canvas.Scale, size,
            isPainting: true, paintTextRenderer: context.Canvas.Text), paint);
        try { PaintPreparedHeader(context); }
        finally { ClearPreparedHeader(); }
    }

    private void PaintPreparedHeader(in PaintContext context)
    {
        if (_headerMarks.Count == 0) { return; }
        using var clip = context.Canvas.Clip(_preparedHeaderClip);
        foreach (var mark in _headerMarks)
        {
            if (mark.Artwork is { } icon) { context.Canvas.DrawIcon(icon, mark.Bounds, mark.Ink); }
            else { context.Canvas.FillRectangle(mark.Bounds, mark.Ink); }
        }
        _preparedHeaders.Paint(context);
    }

    private void ClearPreparedHeader()
    {
        _headerMarks.Clear();
        _preparedHeaders.Clear();
    }

    private readonly record struct HeaderMark(RectangleF Bounds, Color Ink, Icon? Artwork = null);

    internal (int Index, bool After, RectangleF Cue)? ReadToolboxHeader(PointF point)
    {
        if (_columnGeometryDirty || IsLayoutDirty) { return null; }
        var header = new RectangleF(RowArea.Left, 0, RowArea.Width, MathF.Min(_headerHeight, LocalBounds.Height));
        if (!header.Contains(point)) { return null; }

        float width = EffectiveTheme.Metrics.BorderWidth;
        for (int slot = _columnViewport.First; slot < _columnViewport.End; slot++)
        {
            int index = _drawableColumns[slot];
            float left = ColumnStart(index);
            float right = (float)HeaderEnd(index);
            if (point.X < left || point.X >= right) { continue; }
            bool after = point.X >= left + (right - left) / 2;
            float x = Math.Clamp(after ? right : left, header.Left, Math.Max(header.Left, header.Right - width));
            return (index, after, new RectangleF(x, 0, width, header.Height));
        }

        float end = RowArea.X + (float)RelativeColumnPosition(_columnStarts[_columns.Count]);
        return point.X >= end
            ? (-1, false, new RectangleF(Math.Max(header.Left, end), 0, width, header.Height)) : null;
    }

    internal RectangleF ReadToolboxColumnBounds(int index, TableColumn column)
    {
        float x = index < _columns.Count ? ColumnStart(index)
            : RowArea.X + (float)RelativeColumnPosition(_columnStarts[_columns.Count]);
        return new RectangleF(x, 0, column.Width, _headerHeight);
    }

    internal Rectangle ToolboxHeaderClip()
    {
        var bounds = PhysicalBounds;
        float scale = Surface?.Scale ?? 1;
        return new Rectangle(bounds.X, bounds.Y, LayoutRounding.PhysicalEdge(RowArea.Width, scale),
            Math.Min(bounds.Height, LayoutRounding.PhysicalEdge(_headerHeight, scale)));
    }

    internal void PaintToolboxColumn(Canvas canvas, RectangleF bounds, TableColumn column)
    {
        var theme = EffectiveTheme;
        float line = theme.Metrics.BorderWidth;
        canvas.FillRectangle(bounds, theme.Card);
        canvas.FillRectangle(new(bounds.Right - line, bounds.Top, line, bounds.Height), theme.Border);
        canvas.FillRectangle(new(bounds.Left, bounds.Bottom - line, bounds.Width, line), theme.Border);
        var cell = new RectangleF(bounds.X, bounds.Y, bounds.Width, Math.Max(0, bounds.Height - line));
        var content = HeaderContent(cell, column, theme.Metrics, out _, out var glyph);
        if (column.HeaderIcon is { } icon && glyph.Width > 0) canvas.DrawIcon(icon, glyph, theme.Foreground);
        if (content.Width > 0)
        {
            canvas.DrawString(column.Header, HeaderFont(theme), content, theme.Foreground, column.Alignment,
                Alignment.Center, trimming: TextTrimming.CharacterEllipsis);
        }
    }

    private RectangleF HeaderBounds(int column, float line) =>
        new(ColumnStart(column), 0, _columns[column].Width, _headerHeight - line);

    private RectangleF HeaderContent(RectangleF cell, TableColumn column, ThemeMetrics metrics,
        out RectangleF indicator, out RectangleF glyph)
    {
        float padding = metrics.FieldPadding;
        float inside = MathF.Max(0, cell.Width - (2 * padding));
        float reserved = MathF.Min(inside, SortIndicatorWidth(column, metrics));
        float lead = MathF.Min(inside - reserved, HeaderIconWidth(column, metrics));
        float size = MathF.Min(lead, metrics.SmallIconSize);
        glyph = new(cell.X + padding, cell.Y + (cell.Height - size) / 2, size, size);
        var text = new RectangleF(cell.X + padding + lead, cell.Y, inside - reserved - lead, cell.Height);
        indicator = new RectangleF(text.Right, cell.Y, reserved, cell.Height);
        return text;
    }

    private void PrepareSortIndicator(in RectangleF indicator, Color ink)
    {
        float size = MathF.Min(indicator.Width, indicator.Height);
        if (size <= 0) { return; }
        var bounds = new RectangleF(indicator.X + (indicator.Width - size) / 2, indicator.Y + (indicator.Height - size) / 2, size, size);
        var icon = Lucide.Get(_sortDirection == SortDirection.Ascending ? "chevron-up" : "chevron-down");
        _headerMarks.Add(new(bounds, ink, icon));
    }

    private protected override bool IsRowLayer(VisualPart part) =>
        part is HeaderVisual || base.IsRowLayer(part);

    private sealed class HeaderVisual(TableView view) : VisualPart
    {
        protected override IReadOnlyList<ControlPart> Dependencies => [view._preparedHeaders];

        public override void Prepare(PreparationContext context) => view.PrepareHeaders(in context);

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            try
            {
                view.PaintPreparedHeader(context);
                view.PaintNewToolboxTracks(context);
            }
            finally { view.ClearPreparedHeader(); }
        }
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ClearHeaderFocus();
        var point = e.GetPosition(this);
        if (!IsInHeader(point))
        {
            return EditorPointerDown(e);
        }

        // The header belongs to the columns: a press there never chooses a row.
        e.Handled = true;
        if (e.Button != PointerButton.Left)
        {
            return default;
        }

        if (EdgeAt(point.X) is { } edge)
        {
            if (e.ClickCount >= 2)
            {
                _resizeInitial = edge.Width;
                FitColumn(edge);
                if (edge.Width != _resizeInitial) { _fittedColumn = edge; }
                return default;
            }

            // Section 8: the gesture belongs to that column, wherever columns move while it lasts.
            _resizing = edge;
            _resizeInitial = edge.Width;
            _resizeGrab = point.X - ColumnEnd(edge);
            return default;
        }

        _pressedColumn = SortableAt(point.X);
        _pressedButton = e.Button;
        if (_pressedColumn is not null)
        {
            _headerPress.PressPointer();
        }

        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_resizing is { } column)
        {
            e.Handled = true;
            var index = _columns.IndexOf(column);
            if (index < 0)
            {
                _resizing = null;
                return default;
            }

            column.Width = e.GetPosition(this).X - _resizeGrab - ColumnStart(index);
            return default;
        }

        return base.OnPointerMove(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_resizing is { } resized && e.Button == PointerButton.Left)
        {
            _resizing = null;
            if (resized.Table == this && resized.Width != _resizeInitial) { SaveColumnPersonalization(resized); }
            e.Handled = true;
            return default;
        }

        if (_fittedColumn is { } fitted && e.Button == PointerButton.Left)
        {
            _fittedColumn = null;
            if (fitted.Table == this && fitted.Width != _resizeInitial) { SaveColumnPersonalization(fitted); }
        }

        var pressed = _pressedColumn;
        _pressedColumn = null;
        if (pressed is null)
        {
            return base.OnPointerUp(e);
        }

        // Section 8: only the same button released inside the same column's header sorts; anywhere else cancels.
        var point = e.GetPosition(this);
        var inside = !e.OutsideSurface && pressed.Table == this && e.Button == _pressedButton
            && IsInHeader(point) && EdgeAt(point.X) is null && SortableAt(point.X) == pressed;
        e.Handled = true;
        if (!_headerPress.ReleasePointer(inside) || !pressed.Sortable)
        {
            return default;
        }

        // A click sorts ascending, and again reverses.
        return SortHeader(pressed);
    }

    private async ValueTask SortFromHeaderAsync(TableColumn column, SortDirection direction)
    {
        var source = _source;
        var membership = column.Membership;
        var attachment = Attachment;
        var result = await SortCoreAsync(column, direction);
        if (!result.IsSuccess && Attachment == attachment && _source == source && column.Table == this &&
            column.Membership == membership && Surface?.Host?.Application is { } app)
        {
            await app.ReportBuiltInFailureAsync(this, result.Error);
        }
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint)
    {
        if (Cursor is { } cursor) { return cursor; }
        if (!IsInHeader(localPoint)) { return null; }
        if (EdgeAt(localPoint.X) is not null) { return Input.Cursor.ResizeHorizontal; }
        return SortableAt(localPoint.X) is not null ? Input.Cursor.Hand : null;
    }

    internal void ColumnSortabilityChanged(TableColumn column)
    {
        _toolboxColumnRevision++;
        if (!column.Sortable && _pressedColumn == column)
        {
            _pressedColumn = null;
            _headerPress.Cancel();
        }
        Invalidate(Affects.Paint);
    }

    /// <inheritdoc/>
    internal override void CaptureEnded()
    {
        _resizing = null;
        _fittedColumn = null;
        _pressedColumn = null;
        _headerPress.Cancel();
        base.CaptureEnded();
    }

    // A column leaving ends the header gesture that belonged to it.
    private void HeaderColumnLeft(TableColumn column)
    {
        if (_keyboardHeader?.Column == column) { ClearHeaderFocus(); }
        if (_resizing == column)
        {
            _resizing = null;
        }

        if (_fittedColumn == column) { _fittedColumn = null; }
        if (_pressedColumn == column)
        {
            _pressedColumn = null;
            _headerPress.Cancel();
        }
    }

    private bool IsInHeader(PointF point) =>
        _columns.Count > 0 && point.Y >= 0 && point.Y < _headerHeight && point.X >= 0 && point.X < RowArea.Right;

    // The column whose end line is within reach of x, or null.
    private TableColumn? EdgeAt(float x)
    {
        int index = FindHeaderColumn(x - _resizeReach, includeEnd: true);
        return index >= 0 && HeaderEnd(index) <= x + _resizeReach ? _columns[index] : null;
    }

    private TableColumn? SortableAt(float x)
    {
        int index = FindHeaderColumn(x, includeEnd: false);
        return index >= 0 && _columns[index] is { Sortable: true } column ? column : null;
    }

    private int FindHeaderColumn(double x, bool includeEnd)
    {
        EnsureColumnGeometry();
        int low = 0;
        int high = _drawableCount;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            double end = HeaderEnd(_drawableColumns[middle]);
            if (end < x || !includeEnd && end == x) { low = middle + 1; }
            else { high = middle; }
        }
        return low < _drawableCount ? _drawableColumns[low] : -1;
    }

    private double HeaderEnd(int index) => RowArea.X + RelativeColumnPosition(_columnStarts[index + 1]);

    private float ColumnEnd(TableColumn column)
    {
        var index = _columns.IndexOf(column);
        return index < 0 ? 0 : (float)HeaderEnd(index);
    }

    // A double click on a column's end line fits it to its header and the cells now read, with the field padding.
    private void FitColumn(TableColumn column)
    {
        var index = _columns.IndexOf(column);
        var unbounded = new SizeF(float.PositiveInfinity, float.PositiveInfinity);
        var theme = EffectiveTheme;
        var widest = MeasureText(column.Header, HeaderFont(theme), unbounded).Width +
            SortIndicatorWidth(column, theme.Metrics) + HeaderIconWidth(column, theme.Metrics);
        for (var slot = 0; index >= 0 && slot < CacheLength; slot++)
        {
            if (CachedIndexAt(slot) >= 0 && CellForColumn(slot, index) is { Length: > 0 } text)
            {
                widest = MathF.Max(widest, MeasureText(text, unbounded).Width);
            }
        }

        column.Width = widest + (2 * theme.Metrics.FieldPadding);
    }

    private static float HeaderIconWidth(TableColumn column, ThemeMetrics metrics) =>
        column.HeaderIcon == null ? 0 : metrics.SmallIconSize + metrics.IconGap;

    /// <summary>Shows the order already applied by an external source without sorting the rows again.</summary>
    public void SetSortIndicator(TableColumn column, SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(column);
        VerifyColumnMutation();
        if (column.Table != this) throw new ArgumentException("Column belongs to a different table.", nameof(column));
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        SetSort(direction == SortDirection.None ? null : column, direction);
    }

    private bool HasSortIndicator(TableColumn column) => column == _sortColumn && _sortDirection != SortDirection.None;

    private float SortIndicatorWidth(TableColumn column, ThemeMetrics metrics) =>
        column.Sortable || HasSortIndicator(column) ? metrics.SmallIconSize : 0;

    // The header font: the theme's small font, semibold, made again only when that font changes.
    private Font HeaderFont(Theme theme)
    {
        var small = theme.SmallFont;
        if (_headerFont is null || !ReferenceEquals(small, _headerSource))
        {
            _headerSource = small;
            _headerFont = new Font(small.Family, small.Size, 600, small.Style);
        }

        return _headerFont;
    }
}
