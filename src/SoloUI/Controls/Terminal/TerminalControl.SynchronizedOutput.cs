using System.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private HeldGrid? _heldGrid;
    private UITimer? _synchronizedOutputTimer;

    internal bool HoldsSynchronizedOutput => _heldGrid is not null;

    private void SynchronizedOutputChanged(bool held)
    {
        if (!held)
        {
            var former = _heldGrid;
            _screen.PublishSelection();
            _heldGrid = null;
            _synchronizedOutputTimer?.Stop();
            if (former is not null && former.Alternate != _screen.IsAlternate) { SwitchBuffer(_screen.IsAlternate); }
            return;
        }

        // Capture the completed contents at each begin boundary, even when both markers arrived in one PTY read.
        OnShellOutput();
        var position = ReadPosition(CellHeight);
        int first = VisibleTimelineStart(position);
        int visible = GridBounds.IsEmpty ? _screen.Rows : (int)MathF.Ceiling((GridBounds.Height + position.IntoRow) / CellHeight);
        var rows = new HeldRow[Math.Min(visible, _screen.TimelineLength - first)];
        for (int index = 0; index < rows.Length; index++)
        {
            var row = ProjectionRow(first + index);
            var cells = row.Cells.AsSpan(0, Math.Min(row.Cells.Length, _screen.Columns)).ToArray();
            byte[]? marks = null;
            if (_find is { Visible: true } find)
            {
                marks = new byte[cells.Length];
                for (int column = 0; column < cells.Length; column++)
                {
                    marks[column] = (byte)find.Mark(first + index, column);
                }
            }
            rows[index] = new(cells, Math.Min(row.Used, cells.Length), IsHighlighted(row), marks,
                ContinuesWrapped(first + index), row.Wrapped, first + index == 0 && row.Continued);
        }
        _heldGrid = new(rows, position, ReadVisibleCaret(), _screen.IsAlternate, _screen.CopySelection(),
            _screen.SelectionEpoch, TimelineBase + first, _colors);
        StartSynchronizedOutputTimer();
    }

    private void StartSynchronizedOutputTimer()
    {
        if (Window?.Host?.Application.IsRunning == true)
        {
            (_synchronizedOutputTimer ??= CreateSynchronizedOutputTimer()).Start();
        }
    }

    /// <inheritdoc/>
    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        if (_heldGrid is not null) { StartSynchronizedOutputTimer(); }
    }

    private UITimer CreateSynchronizedOutputTimer()
    {
        var timer = new UITimer(this) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            ReleaseSynchronizedOutput();
            return default;
        };
        return timer;
    }

    private bool IsHighlighted(TerminalRow row) => _screen.HasSelectionMarks(row);

    private RectangleF? ReadVisibleCaret() => !_outputComplete && AtLiveEnd && _parser.CursorVisible ? CaretBounds() : null;

    internal void ReleaseSynchronizedOutput()
    {
        if (_heldGrid is null) { return; }
        _parser.SetSynchronizedOutput(false);
        OnShellOutput();
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        _historyBar.ResetOverlay();
        StopCopyFlash();
        _linkPointer = null;
        _linkModifiers = default;
        _hoveredLink = _pressedLink = null;
        ReleaseSynchronizedOutput();
        ForgetOutputGrid();
        base.OnDetached(window);
    }

    private sealed record HeldGrid(HeldRow[] Rows, ReadingPosition Position, RectangleF? Caret, bool Alternate, string? Selection,
        long SelectionEpoch, long FirstRow, Dictionary<int, Color> Colors)
    {
        internal bool SelectionCleared { get; set; }
    }
    private readonly record struct HeldRow(TerminalCell[] Cells, int Used, bool Highlighted, byte[]? FindMarks,
        bool FromWrapped, bool Wrapped, bool MissingWrapPrefix);
}
