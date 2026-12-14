using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class TableView
{
    private (TableColumn Column, int Membership)? _keyboardHeader;

    private TableColumn? KeyboardHeader =>
        _keyboardHeader is { } focus && HasKeyboardFocus && focus.Column.Table == this
        && focus.Column.Membership == focus.Membership ? focus.Column : null;

    private protected override bool SuppressRowFocus => KeyboardHeader is not null;

    private bool HandleHeaderKey(KeyEventArgs e)
    {
        if (!HasKeyboardFocus || e.Modifiers != KeyModifiers.None) { return false; }
        if (e.Key == Key.F6) { return ToggleHeaderFocus(e.IsRepeat); }
        if (KeyboardHeader is not { } column) { return false; }
        switch (e.Key)
        {
            case Key.Escape:
                ClearHeaderFocus();
                return true;
            case Key.Left or Key.Right or Key.Home or Key.End:
                MoveHeaderFocus(e.Key, column);
                return true;
            case Key.Enter or Key.NumpadEnter or Key.Space:
                if (!e.IsRepeat) { ActivateHeader(column); }
                return true;
            default:
                return false;
        }
    }

    private bool ToggleHeaderFocus(bool repeat)
    {
        if (repeat) { return _keyboardHeader.HasValue; }
        if (_keyboardHeader.HasValue)
        {
            ClearHeaderFocus();
            return true;
        }

        EnsureColumnGeometry();
        if (_drawableCount == 0) { return false; }
        int slot = Array.BinarySearch(_drawableColumns, 0, _drawableCount, _focusedColumn);
        int firstVisible = Math.Min(_columnViewport.First, _drawableCount - 1);
        SetHeaderFocus(slot >= 0 ? slot : firstVisible);
        return true;
    }

    private void MoveHeaderFocus(Key key, TableColumn column)
    {
        EnsureColumnGeometry();
        if (_drawableCount == 0)
        {
            ClearHeaderFocus();
            return;
        }

        int slot = Array.BinarySearch(_drawableColumns, 0, _drawableCount, _columns.IndexOf(column));
        int target = key switch
        {
            Key.Home => 0,
            Key.End => _drawableCount - 1,
            Key.Left => (slot >= 0 ? slot : ~slot) - 1,
            _ => slot >= 0 ? slot + 1 : ~slot,
        };
        SetHeaderFocus(Math.Clamp(target, 0, _drawableCount - 1));
    }

    private void SetHeaderFocus(int slot)
    {
        int index = _drawableColumns[slot];
        var column = _columns[index];
        _keyboardHeader = (column, column.Membership);
        RevealHeader(index);
        Invalidate(Affects.Paint);
    }

    private void RevealHeader(int index)
    {
        double left = _columnStarts[index];
        double right = _columnStarts[index + 1];
        double width = RowArea.Width;
        double offset = HorizontalOffset;
        if (left < offset || right - left > width) { SetColumnOffset(left); }
        else if (right > offset + width) { SetColumnOffset(right - width); }
    }

    private void ActivateHeader(TableColumn column)
    {
        var source = _source;
        var host = Surface?.Host;
        if (source is null || host is null || !column.Sortable) { return; }
        var navigation = ReadHeaderNavigation(column);
        EnsureColumnGeometry();
        RevealHeader(_columns.IndexOf(column));
        // Revealing can load provider rows and run callbacks before the ordinary request starts.
        if (KeyboardHeader != column || ReadHeaderNavigation(column) != navigation || Surface?.Host != host
            || !column.Sortable || !CanTakeInput || !HasVisibleHeader(column)) { return; }
        host.Application.Boundary.Observe(SortHeader(column));
    }

    private bool HasVisibleHeader(TableColumn column)
    {
        var header = DesignHeaderBounds(column);
        if (header.Width <= 0 || header.Height <= 0) { return false; }
        var scale = Surface?.Scale ?? 1;
        var bounds = PhysicalBounds;
        var physical = Rectangle.FromLTRB(bounds.X + LayoutRounding.PhysicalEdge(header.Left, scale),
            bounds.Y + LayoutRounding.PhysicalEdge(header.Top, scale), bounds.X + LayoutRounding.PhysicalEdge(header.Right, scale),
            bounds.Y + LayoutRounding.PhysicalEdge(header.Bottom, scale));
        return physical.Width > 0 && physical.Height > 0 && WindowFrame.ClipOf(this).IntersectsWith(physical);
    }

    private void ClearHeaderFocus()
    {
        if (!_keyboardHeader.HasValue) { return; }
        _keyboardHeader = null;
        Invalidate(Affects.Paint);
    }

    private void PrepareHeaderFocus(in RectangleF cell, float border, Color ring)
    {
        float line = MathF.Min(MathF.Min(cell.Width, cell.Height), border);
        _headerMarks.Add(new(new(cell.Left, cell.Top, cell.Width, line), ring));
        _headerMarks.Add(new(new(cell.Left, cell.Bottom - line, cell.Width, line), ring));
        _headerMarks.Add(new(new(cell.Left, cell.Top, line, cell.Height), ring));
        _headerMarks.Add(new(new(cell.Right - line, cell.Top, line, cell.Height), ring));
    }
}
