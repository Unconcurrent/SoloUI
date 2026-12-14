namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalScreen
{
    internal IEnumerable<TerminalRow> RetainedPrimaryNewestFirst()
    {
        int last = _primary.Lines.Length - 1;
        while (last >= 0 && IsUnanchoredSpaceRow(_primary.Lines[last], selection: 0)) { last--; }
        for (int index = last; index >= 0; index--) { yield return _primary.Lines[index]; }
        for (int index = _history.Count - 1; index >= 0; index--) { yield return _history[index]; }
    }

    internal void ImportPrimaryHistory(IReadOnlyList<TerminalRow> newestFirst)
    {
        if (newestFirst.Count == 0 || _history.Capacity == 0) { return; }

        // No cursor is supplied. The reflow is entirely historical and cannot join the fresh shell's first line.
        var layout = new Reflow(_primary.Columns, rows: 0, _history.Capacity, selection: 0);
        for (int index = newestFirst.Count - 1; index >= 0; index--)
        {
            layout.Append(newestFirst[index], cursor: null, watch: false);
        }
        layout.Finish();
        for (int index = layout.FirstRetained; index < layout.TotalRows; index++)
        {
            if (_history.Count == _history.Capacity) { RememberDiscardedSelection(_history[0]); }
            _ = _history.Append(layout.RowAt(index));
        }
    }
}
