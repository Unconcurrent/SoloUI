namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalFindBar
{
    internal bool HasMarksInRow(int row)
    {
        if (_displayed is not { } result) { return false; }
        if (_activeRange is { } active && active.First.Row <= row && row <= active.Last.Row) { return true; }
        int index = result.LowerBound(new(row, 0), useEnd: true);
        return index < result.Matches.Count && result.Matches[index].First.Row <= row;
    }

    internal int Mark(int row, int column)
    {
        if (_displayed is not { } result) { return 0; }
        var point = new TerminalPoint(row, column);
        if (_activeRange is { } active && TerminalFindScan.Compare(active.First, point) <= 0 &&
            TerminalFindScan.Compare(active.Last, point) >= 0) { return 2; }
        int index = result.LowerBound(point, useEnd: true);
        if (index == result.Matches.Count || TerminalFindScan.Compare(result.Matches[index].First, point) > 0) { return 0; }
        return 1;
    }
}
