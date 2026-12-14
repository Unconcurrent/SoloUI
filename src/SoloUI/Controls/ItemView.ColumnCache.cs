namespace SoloUI.Controls;

/// <content>Retained text for one row's current horizontal viewport.</content>
public abstract partial class ItemView
{
    private sealed class ColumnCache
    {
        private string?[] _values = [];
        private int _first;
        private int _end;

        internal bool Covers(int first, int end) => first >= _first && end <= _end;

        internal string Get(int column) =>
            column >= _first && column < _end ? _values[column % _values.Length] ?? string.Empty : string.Empty;

        internal void Read(ItemView view, TableSource source, int row, int[] columns, (int First, int End) viewport, bool replacingRow)
        {
            var (first, end) = viewport;
            if (!replacingRow && first == _first && end == _end)
            {
                return;
            }

            var keepFirst = replacingRow ? first : Math.Max(first, _first);
            var keepEnd = replacingRow ? first : Math.Min(end, _end);
            ResizeOrClear(end - first, keepFirst, keepEnd);
            _first = _end = 0;
            var version = view._rowCacheVersion;
            if (!ReadRange(view, source, row, version, columns, first, Math.Min(end, keepFirst)) ||
                !ReadRange(view, source, row, version, columns, Math.Max(first, Math.Max(keepFirst, keepEnd)), end))
            {
                Array.Clear(_values);
                return;
            }
            _first = first;
            _end = end;
        }

        private void ResizeOrClear(int required, int keepFirst, int keepEnd)
        {
            if (required > _values.Length)
            {
                var previous = _values;
                _values = new string[Math.Max(required, 2 * previous.Length)];
                for (var column = keepFirst; column < keepEnd; column++)
                {
                    _values[column % _values.Length] = previous[column % previous.Length];
                }

                return;
            }

            for (var column = _first; column < _end; column++)
            {
                if (column < keepFirst || column >= keepEnd) { _values[column % _values.Length] = null; }
            }
        }

        private bool ReadRange(ItemView view, TableSource source, int row, int version, int[] columns, int first, int end)
        {
            for (var column = first; column < end; column++)
            {
                var value = view.ReadCell(source, row, columns[column]);
                if (version != view._rowCacheVersion) { return false; }
                _values[column % _values.Length] = value;
            }
            return true;
        }
    }
}
