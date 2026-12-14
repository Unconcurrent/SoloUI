namespace SoloUI.Controls.Terminal;

internal sealed class TerminalHistory(int limit)
{
    private readonly TerminalRow?[] _rows = new TerminalRow?[limit];
    private int _start;
    internal int Capacity => _rows.Length;
    internal int Count { get; private set; }

    internal TerminalRow this[int index] => _rows[(_start + index) % _rows.Length] ??
        throw new InvalidOperationException("The terminal history row is absent.");

    internal TerminalRow? Append(TerminalRow row)
    {
        if (_rows.Length == 0) { return row; }
        int offset = (_start + Count) % _rows.Length;
        var retired = _rows[offset];
        _rows[offset] = row;
        if (Count == _rows.Length) { _start = (_start + 1) % _rows.Length; }
        else { Count++; }
        return retired;
    }

    internal TerminalRow? RemoveLast()
    {
        if (Count == 0) { return null; }
        int offset = (_start + --Count) % _rows.Length;
        var row = _rows[offset];
        _rows[offset] = null;
        return row;
    }

    internal void Clear()
    {
        Array.Clear(_rows);
        _start = Count = 0;
    }

    internal IEnumerable<TerminalRow> Rows()
    {
        for (int index = 0; index < Count; index++) { yield return this[index]; }
    }
}
