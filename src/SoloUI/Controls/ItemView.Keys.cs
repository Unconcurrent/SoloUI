namespace SoloUI.Controls;

/// <content>Selection and cursors follow an indexed membership snapshot when a binding changes order.</content>
public abstract partial class ItemView
{
    private void AddRun(int start, int count) => _selection.Add(start, count);

    private void RemoveRun(int start, int count) => _selection.Remove(start, count);

    private void ClearRuns() => _selection.Clear();

    private void RevalidateDetachedOrder()
    {
        if (_subscribed is null) { Revalidate(reset: false); }
    }

    private void SelectOnly(int start, int count)
    {
        _selection.Clear();
        _selection.Add(start, count);
    }

    private void Revalidate(bool reset)
    {
        var source = Source;
        var count = source?.Count ?? 0;
        var current = source?.GetOrderSnapshot();
        if (current is not null && _order is { } previous && previous != current && _selection.Count != 0)
        {
            RestoreRuns(previous, current);
        }
        else if (current is null)
        {
            if (reset) { ClearRuns(); }
            else if (_selection.Ranges is { Count: > 0 } runs && runs[^1].End > count)
            {
                _selection.Remove(count, runs[^1].End - count);
            }
        }

        _order = current;
        _focused = Found(current, _hasFocusedKey, _focusedKey, _focused, count);
        _anchor = Found(current, _hasAnchorKey, _anchorKey, _anchor, count);
        RefreshCursorKeys();
    }

    private void RefreshCursorKeys()
    {
        _hasFocusedKey = TryGetKey(_focused, out _focusedKey);
        _hasAnchorKey = TryGetKey(_anchor, out _anchorKey);
    }

    private bool TryGetKey(int index, out long key)
    {
        if (_order is { } order && (uint)index < (uint)order.Count)
        {
            key = order.GetKey(index);
            return true;
        }

        key = 0;
        return false;
    }

    private static int Found(IItemOrderSnapshot? order, bool hasKey, long key, int position, int count)
    {
        if (hasKey && order?.IndexOfKey(key) is int index && (uint)index < (uint)count)
        {
            return index;
        }

        return Math.Min(position, count - 1);
    }

    private void RestoreRuns(IItemOrderSnapshot previous, IItemOrderSnapshot current)
    {
        _restored.Clear();
        if (_selection.Count < current.Count / 2)
        {
            RestoreSparse(previous, current);
        }
        else
        {
            RestoreDense(previous, current);
        }

        _selection.ReplaceWith(_restored);
        _restored.Clear();
    }

    private void RestoreSparse(IItemOrderSnapshot previous, IItemOrderSnapshot current)
    {
        if (_found.Length < _selection.Count) { _found = new int[_selection.Count]; }
        var found = 0;
        foreach (var range in _selection.Ranges)
        {
            var end = Math.Min(range.End, previous.Count);
            for (var index = range.Start; index < end; index++)
            {
                var at = current.IndexOfKey(previous.GetKey(index));
                if ((uint)at < (uint)current.Count) { _found[found++] = at; }
            }
        }

        Array.Sort(_found, 0, found);
        for (var item = 0; item < found;)
        {
            var start = _found[item++];
            var end = start + 1;
            while (item < found && _found[item] == end) { item++; end++; }
            _restored.Add(start, end - start);
        }
    }

    private void RestoreDense(IItemOrderSnapshot previous, IItemOrderSnapshot current)
    {
        var start = -1;
        for (var index = 0; index < current.Count; index++)
        {
            if (_selection.Contains(previous.IndexOfKey(current.GetKey(index))))
            {
                if (start < 0) { start = index; }
            }
            else if (start >= 0)
            {
                _restored.Add(start, index - start);
                start = -1;
            }
        }

        if (start >= 0) { _restored.Add(start, current.Count - start); }
    }
}
