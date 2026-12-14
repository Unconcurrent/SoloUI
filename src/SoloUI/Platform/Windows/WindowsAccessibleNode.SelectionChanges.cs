namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsAccessibleNode
{
    // UI Automation's InvalidateLimit bounds selection delta work, independently of the source/selection size.
    private const int _selectionLimit = 20;
    private long[]? _selectionKeys;
    private int _selectionCount;

    private void RememberSelection(IControlRecords? records)
    {
        if (records is null) { return; }
        _selectionKeys ??= new long[_selectionLimit];
        _selectionCount = records.SelectedCount;
        if (_selectionCount <= _selectionLimit)
        { _ = records.ReadSelectedKeys(_selectionKeys.AsSpan(0, _selectionCount)); }
    }

    private void RefreshSelection(IControlRecords? records, bool sourceChanged)
    {
        if (records is null) { _selectionKeys = null; _selectionCount = 0; return; }
        int total = records.SelectedCount;
        Span<long> current = stackalloc long[_selectionLimit];
        int count = total <= _selectionLimit ? records.ReadSelectedKeys(current[..total]) : 0;
        var before = _selectionKeys.AsSpan(0, Math.Min(_selectionCount, _selectionLimit));
        var after = current[..count];
        if (!sourceChanged && total == _selectionCount && total <= _selectionLimit && before.SequenceEqual(after)) { return; }
        Server.RememberSelectionNotification(Control, records);
        if (total == 1)
        {
            WindowsAutomationCom.SelectionEvent(Server.Node(Control, after[0]), 20012);
        }
        else if (sourceChanged || total > _selectionLimit || _selectionCount > _selectionLimit ||
            ChangedKeys(before, after) > _selectionLimit)
        {
            WindowsAutomationCom.SelectionEvent(this, 20013);
        }
        else
        {
            bool invalidated = false;
            foreach (long key in before)
            {
                if (after.Contains(key)) { continue; }
                if (records.IndexOfKey(key) < 0) { invalidated = true; }
                else { WindowsAutomationCom.SelectionEvent(Server.Node(Control, key), 20011); }
            }
            foreach (long key in after)
            {
                if (!before.Contains(key)) { WindowsAutomationCom.SelectionEvent(Server.Node(Control, key), 20010); }
            }
            if (invalidated) { WindowsAutomationCom.SelectionEvent(this, 20013); }
        }
        RememberSelection(records);
    }

    private static int ChangedKeys(ReadOnlySpan<long> before, ReadOnlySpan<long> after)
    {
        int count = 0;
        foreach (long key in before) { if (!after.Contains(key)) { count++; } }
        foreach (long key in after) { if (!before.Contains(key)) { count++; } }
        return count;
    }
}
