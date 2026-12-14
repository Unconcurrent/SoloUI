using System.Buffers;
using System.Globalization;
using System.Text;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    internal ulong ScreenRevision { get; private set; }
    private Action<TerminalModelUpdate>? _modelUpdated;
    private Action<TerminalPaint>? _gridPresented;
    private Action<TerminalOutput>? _bytesAppended;
    private Action? _observationRetired;
    internal event Action<TerminalOutput> BytesAppended
    {
        add => _bytesAppended += value;
        remove => _bytesAppended -= value;
    }
    internal event Action ObservationRetired
    {
        add => _observationRetired += value;
        remove => _observationRetired -= value;
    }
    internal event Action<TerminalModelUpdate> ModelUpdated
    {
        add => _modelUpdated += value;
        remove => _modelUpdated -= value;
    }
    internal event Action<TerminalPaint> GridPresented
    {
        add => _gridPresented += value;
        remove => _gridPresented -= value;
    }
    internal event Action<TerminalControlCode> ControlCode
    {
        add => _parser.CodeObserved += value;
        remove => _parser.CodeObserved -= value;
    }

    private void AdvanceModel(string cause)
    {
        ulong before = ScreenRevision++;
        _modelUpdated?.Invoke(new(before, ScreenRevision, OutputRevision, _screen.IsAlternate, cause));
    }

    private void ObservePaint(Canvas canvas)
    {
        bool cycles = TerminalCyclesTrace.Log.IsEnabled();
        if ((_gridPresented is null && !ScrollFrameTrace.Log.IsEnabled() && !cycles) || _heldGrid is not null ||
            canvas.RasterBounds.IsEmpty) { return; }
        int top = ViewportTop;
        Surface?.Host?.Frame.RecordTerminalPaint(canvas, this,
            new(0, ScreenRevision, OutputRevision, _screen.IsAlternate, AtLiveEnd, Attachment, top,
                ViewportTopPadding, Rows, Columns, cycles ? _outputOffset : 0,
                cycles && top < _screen.TimelineLength ? CyclePrefix(_screen.TimelineRow(top)) : 0,
                cycles ? CyclePrefix(_screen.VisibleRows[_screen.CursorRow]) : 0));
    }

    // A fixed-size witness for the first characters of the rendered row. The benchmark uses deterministic tokens.
    private static int CyclePrefix(TerminalRow row)
    {
        uint hash = 2166136261;
        for (int i = 0; i < 8; i++)
        {
            string? text = i < row.Cells.Length ? row.Cells[i].Text : null;
            hash = unchecked((hash ^ (text is { Length: > 0 } ? text[0] : ' ')) * 16777619);
        }
        return unchecked((int)hash);
    }

    internal int ViewportTop => Math.Max(0, _viewportHistory - ScrollOffset);
    internal int ViewportTopPadding => Math.Max(0, -_viewportHistory);

    internal void DeliverPaint(TerminalPaint paint)
    {
        if (paint.Attachment != Attachment || !IsVisibleInTree || IsDisposingOrDisposed) { return; }
        if (ScrollFrameTrace.Log.IsEnabled())
        {
            ScrollFrameTrace.Log.TerminalPresented((long)paint.Paint, (long)paint.OutputRevision, paint.ViewportTop);
        }
        _gridPresented?.Invoke(paint);
    }

    internal TerminalEditResult ReplaceGrapheme(ulong revision, bool alternate, int row, int column, string expected, string replacement)
        => ReplaceGraphemes(revision, alternate, timeline: false, [new(row, column, expected, replacement)]);

    internal TerminalEditResult ReplaceGraphemes(ulong revision, bool alternate, bool timeline,
        ReadOnlySpan<TerminalGraphemeReplacement> changes)
    {
        VerifyMutable();
        if (ScreenRevision != revision || _screen.IsAlternate != alternate) return TerminalEditResult.Stale;
        if (_heldGrid is not null) return TerminalEditResult.Held;
        HashSet<(int Row, int Column)>? positions = changes.Length > 1 ? new(changes.Length) : null;
        int count = timeline ? _screen.TimelineLength : _screen.Rows;
        bool changed = false;
        foreach (var edit in changes)
        {
            if ((uint)edit.Row >= (uint)count || (uint)edit.Column >= (uint)_screen.Columns ||
                edit.Expected is null || edit.Replacement is null || !TryGraphemeWidth(edit.Replacement, out int width) ||
                positions?.Add((edit.Row, edit.Column)) == false) return TerminalEditResult.Invalid;
            var row = timeline ? _screen.TimelineRow(edit.Row) : _screen.VisibleRows[edit.Row];
            if ((uint)edit.Column >= (uint)row.Cells.Length) return TerminalEditResult.Invalid;
            var cell = row.Cells[edit.Column];
            if (cell.Continuation || cell.Text is null || cell.Width != width) return TerminalEditResult.Invalid;
            if (!string.Equals(cell.Text, edit.Expected, StringComparison.Ordinal)) return TerminalEditResult.Stale;
            changed |= cell.Text != edit.Replacement;
        }
        if (!changed) return TerminalEditResult.Applied;

        RecordOutputGrid();
        foreach (var edit in changes)
        {
            if (edit.Expected == edit.Replacement) continue;
            var row = timeline ? _screen.TimelineRow(edit.Row) : _screen.VisibleRows[edit.Row];
            row.Cells[edit.Column] = row.Cells[edit.Column] with { Text = edit.Replacement };
            row.Revision++;
        }
        OnShellOutput();
        AdvanceModel("edit");
        return TerminalEditResult.Applied;
    }

    private static bool TryGraphemeWidth(string text, out int width)
    {
        width = 0;
        if (text.Length == 0 || StringInfo.GetNextTextElementLength(text.AsSpan()) != text.Length) return false;
        var remaining = text.AsSpan();
        do
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out int consumed) != OperationStatus.Done ||
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or
                    UnicodeCategory.ParagraphSeparator) return false;
            if (remaining.Length == text.Length) width = TerminalWidth.Of(rune);
            remaining = remaining[consumed..];
        } while (!remaining.IsEmpty);
        return width > 0;
    }
}

internal enum TerminalEditResult { Applied, Stale, Held, Invalid }
internal readonly record struct TerminalGraphemeReplacement(int Row, int Column, string Expected, string Replacement);
internal readonly record struct TerminalOutput(long Offset, ulong OutputRevision, byte[] Bytes);
internal readonly record struct TerminalModelUpdate(ulong Before, ulong Revision, ulong OutputRevision, bool Alternate, string Cause);
internal readonly record struct TerminalPaint(ulong Paint, ulong Revision, ulong OutputRevision, bool Alternate, bool LiveEnd,
    int Attachment, int ViewportTop, int ViewportTopPadding, int Rows, int Columns,
    long CycleBytes = 0, int CycleHead = 0, int CycleTail = 0);
