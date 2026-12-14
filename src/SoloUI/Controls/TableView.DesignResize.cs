using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

public partial class TableView
{
    internal bool AllowsItemResize => !_columnGeometryDirty && !CapturesTableBar() &&
        (_edit is null || _edit is { IsBusy: false, Editor: TextBox { HasStockDesignMoveLayout: true } editor } &&
            ReferenceEquals(editor.Parent, this));

    internal TableCellResizeBasis? ReadCellResizeBasis() =>
        _edit is { } edit ? new(edit, edit.Editor.Attachment, SourceRevision, _source?.OrderVersion ?? 0,
            edit.Column.Membership, edit.Row, edit.IsBusy) : null;

    internal (Control Editor, RectangleF Slot)? ReadProjectedCellEditor(ItemResizePaint paint)
    {
        if (_edit is not { } edit || (uint)edit.Row >= (uint)paint.Count) { return null; }
        int column = _columns.IndexOf(edit.Column);
        var row = RowBounds(edit.Row, paint.Rows, paint.RowOffset);
        var slot = ReadEditorSlot(paint.Rows, row, column < 0 ? null : ResizeColumnStart(paint, column), edit.Column.Width);
        return (edit.Editor, slot);
    }

    internal ScrollBar ResizeHorizontalBar => _horizontal;

    internal bool ResizeNeedsHorizontal(SizeF size, int count) =>
        WantsHorizontalBar(size, _columnStarts[_columns.Count], count);

    internal ItemResizePaint ReadResizeColumns(ItemResizePaint paint, bool show, Rectangle bounds, float scale,
        out ToolboxTableTrack? track)
    {
        track = null;
        var offset = show ? _columnOffset : default;
        if (show)
        {
            double extent = _columnStarts[_columns.Count];
            offset.Clamp(Math.Max(0, extent - paint.Rows.Width));
            Rectangle device = _horizontal.ProjectExactChildSlot(HorizontalBarSlot(paint.Rows), bounds, scale);
            track = MakeResizeTrack(_horizontal, device, (float)Math.Min(float.MaxValue, extent),
                paint.Rows.Width, offset, scale);
        }
        var (first, end) = ReadColumnViewport(offset.Value, paint.Rows.Width);
        return paint with { FirstColumn = first, EndColumn = end, Column = offset };
    }

    private float ResizeColumnStart(ItemResizePaint paint, int index) =>
        paint.Rows.X + (float)paint.Column.SubtractFrom(_columnStarts[index]);

    internal void PrepareResizeRow(Rows rows, Theme theme, ItemResizePaint paint, int index, RectangleF row, Color foreground)
    {
        if (paint.Prepared is { } prepared)
        {
            if (index < prepared.Band.FirstRow || index >= prepared.Band.EndRow) { return; }
            for (int cell = prepared.Band.FirstColumn; cell < prepared.Band.EndColumn; cell++)
            {
                AddResizeCell(rows, theme, paint, row, foreground, cell, prepared.Read(index, cell));
            }
            return;
        }
        int slot = CachedSlot(index);
        if (slot < 0) { return; }
        for (int cell = paint.FirstColumn; cell < paint.EndColumn; cell++)
        {
            AddResizeCell(rows, theme, paint, row, foreground, cell, CachedCellAt(slot, cell));
        }
    }

    private void AddResizeCell(Rows rows, Theme theme, ItemResizePaint paint, RectangleF row, Color foreground, int cell, string text)
    {
        int column = _drawableColumns[cell];
        var bounds = new RectangleF(ResizeColumnStart(paint, column), row.Y, _columns[column].Width, row.Height);
        AddRowText(rows, theme, text, bounds, foreground, _columns[column].Alignment);
    }
}

internal readonly record struct TableCellResizeBasis(object Session, int EditorAttachment, int Source, int Order,
    int Column, int Row, bool Busy);
