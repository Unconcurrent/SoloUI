using System.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private CopyFlash? _copyFlash;
    private UITimer? _copyFlashTimer;

    internal bool IsCopyFlashActive => _copyFlash is not null;

    /// <summary>Copies the visible selection to the hosting application's clipboard.</summary>
    public void Copy()
    {
        VerifyMutable();
        _ = CopySelection(clear: false);
    }

    private bool CopySelection(bool clear)
    {
        if (Window?.Host?.Application is not { } application) { return false; }
        var held = _heldGrid;
        var text = held is null ? _screen.CopySelection() : held.SelectionCleared ? null : held.Selection;
        if (text is not { Length: > 0 }) { return false; }
        long epoch = held?.SelectionEpoch ?? _screen.SelectionEpoch;
        var flash = CaptureCopyFlash(held);
        if (!application.Clipboard.SetText(text).IsSuccess) { return false; }

        if (clear)
        {
            if (held is not null) { held.SelectionCleared = true; }
            if (_screen.SelectionEpoch == epoch) { EndSelectionGesture(); }
            _screen.ClearCopiedSelection(epoch);
        }
        _copyFlash = flash;
        var timer = _copyFlashTimer ??= CreateCopyFlashTimer();
        timer.Stop();
        timer.Start();
        RefreshPaint();
        return true;
    }

    private UITimer CreateCopyFlashTimer()
    {
        var timer = new UITimer(this) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { StopCopyFlash(); RefreshPaint(); return default; };
        return timer;
    }

    private void StopCopyFlash()
    {
        _copyFlashTimer?.Stop();
        _copyFlash = null;
    }

    private CopyFlash CaptureCopyFlash(HeldGrid? held)
    {
        if (held is not null) { return new(held, 0, []); }
        var position = ReadPosition(CellHeight);
        int first = VisibleTimelineStart(position);
        int count = Math.Min((int)MathF.Ceiling((GridBounds.Height + position.IntoRow) / CellHeight),
            _screen.TimelineLength - first);
        var copied = new CopiedRow[count];
        for (int i = 0; i < copied.Length; i++)
        {
            var row = ProjectionRow(first + i);
            if (_screen.HasSelectionMarks(row))
            {
                copied[i] = CaptureCopiedRow(row, Math.Min(row.Cells.Length, _screen.Columns), row.SelectionEpoch);
            }
        }
        return new(null, TimelineBase + first, copied);
    }

    private static CopiedRow CaptureCopiedRow(TerminalRow row, int length, long epoch)
    {
        var source = row.Cells.AsSpan(0, length);
        int first = 0, last = source.Length;
        while (first < last && !source[first].Selected) { first++; }
        while (last > first && !source[last - 1].Selected) { last--; }
        var cells = new CopiedCell[last - first];
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = source[first + i];
            if (cell.Selected && !cell.Continuation) { cells[i] = new(cell.Text, cell.Width + 1); }
        }
        return new(row, epoch, first, cells);
    }

    private CopiedRow FindCopiedRow(TerminalRow row, int rowIndex)
    {
        if (_copyFlash is not { Held: null } flash) { return default; }
        long index = TimelineBase + rowIndex - flash.FirstRow;
        if (index < 0 || index >= flash.Rows.Length) { return default; }
        var copied = flash.Rows[(int)index];
        return copied.Source == row && copied.Epoch == row.SelectionEpoch ? copied : default;
    }

    private bool HitsVisibleSelection(PointF point)
    {
        int column = ColumnAt(point.X);
        if (_heldGrid is { } held)
        {
            int row = RowAt(point.Y, held.Position.IntoRow);
            if (held.SelectionCleared || (uint)row >= (uint)held.Rows.Length) { return false; }
            var visible = held.Rows[row];
            return visible.Highlighted && (uint)column < (uint)visible.Cells.Length && visible.Cells[column].Selected;
        }
        var position = ReadPosition(CellHeight);
        int index = VisibleTimelineStart(position) + RowAt(point.Y, position.IntoRow);
        if ((uint)index >= (uint)_screen.TimelineLength || (uint)column >= (uint)_screen.Columns) { return false; }
        var live = _screen.TimelineRow(index);
        return _screen.IsSelected(live, live.Cells[column]);
    }

    private sealed record CopyFlash(HeldGrid? Held, long FirstRow, CopiedRow[] Rows);

    private readonly record struct CopiedRow(TerminalRow Source, long Epoch, int FirstColumn, CopiedCell[] Cells)
    {
        internal bool Matches(int column, TerminalCell cell) =>
            cell.Selected && Cells is not null && (uint)(column - FirstColumn) < (uint)Cells.Length &&
            Cells[column - FirstColumn] == new CopiedCell(cell.Text, cell.Width + 1);
    }

    private readonly record struct CopiedCell(string? Text, int WidthCode);
}
