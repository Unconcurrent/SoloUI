using System.Drawing;
using SoloUI.Controls;

namespace SoloDB.Browser;

// A measured width belongs to the current result. Only a width chosen by the user
// belongs to the field across results. Never read more than one page to size a view.
internal sealed class BrowserTable : TableView
{
    private sealed class Slot(TableColumn column, int occurrence, int index)
    {
        internal TableColumn Column { get; } = column;
        internal int Occurrence { get; } = occurrence;
        internal int Index { get; } = index;
        internal float Minimum { get; } = column.Width;
        internal float Demand { get; set; }
        internal float Applied { get; set; } = column.Width;
        internal float? Manual { get; set; }
    }

    private readonly Dictionary<(string Scope, string Header, int Occurrence), float> _manual = [];
    private Slot[] _slots = [];
    private int _anchored;
    private float _lastWidth;
    private string _scope = "";
    private bool _measure;
    internal int FillColumn { get; init; } = -1;
    internal int CompactColumns { get; init; }

    internal void ResetWidths()
    {
        _manual.Clear();
        _slots = [];
    }

    internal void Bind(TableSource source, IEnumerable<TableColumn> columns, string scope = "")
    {
        ClearRows();
        _scope = scope;
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        _anchored = 0;
        _slots = columns.Select((column, index) =>
        {
            int occurrence = names.GetValueOrDefault(column.Header);
            names[column.Header] = occurrence + 1;
            var slot = new Slot(column, occurrence, index);
            if (_manual.TryGetValue((scope, column.Header, occurrence), out var width))
                slot.Manual = column.Width = slot.Applied = width;
            AddColumn(column);
            return slot;
        }).ToArray();
        _measure = true;
        Items = source;
    }

    internal void ClearRows()
    {
        RememberWidths();
        Items = null;
        foreach (var column in Columns.ToArray()) RemoveColumn(column);
        _slots = [];
        _anchored = 0;
    }

    private void RememberWidths()
    {
        foreach (var slot in _slots)
        {
            if (slot.Column.Width == slot.Applied) continue;
            // Redistributing earlier columns here would move the divider under the pointer.
            _anchored = slot.Index;
            slot.Manual = slot.Applied = slot.Column.Width;
            _manual[(_scope, slot.Column.Header, slot.Occurrence)] = slot.Applied;
        }
    }

    protected override void ArrangeCore(SizeF size)
    {
        if (Items != null && _slots.Length != 0 && size.Width > 0)
        {
            if (_lastWidth != size.Width) _anchored = 0;
            _lastWidth = size.Width;
            RememberWidths();
            if (_measure)
            {
                MeasurePage(Items);
                _measure = false;
            }
            var metrics = EffectiveTheme.Metrics;
            float scroll = Items.Count * (double)metrics.RowHeight > size.Height - 24 ? metrics.ScrollBarSize : 0;
            Distribute(MathF.Floor(size.Width - scroll));
        }
        base.ArrangeCore(size);
    }

    private void MeasurePage(TableSource source)
    {
        var theme = EffectiveTheme;
        var metrics = theme.Metrics;
        var small = theme.SmallFont;
        var header = new SoloUI.Text.Font(small.Family, small.Size, 600, small.Style);
        var available = new SizeF(float.PositiveInfinity, float.PositiveInfinity);
        int rows = Math.Min(source.Count, Math.Min(Browse.Limit, Math.Max(1, 4096 / _slots.Length)));
        for (int c = 0; c < _slots.Length; c++)
        {
            var slot = _slots[c];
            if (slot.Manual.HasValue) continue;
            var column = slot.Column;
            float width = MeasureText(column.Header, header, available).Width;
            if (column.HeaderIcon != null) width += metrics.SmallIconSize + metrics.IconGap;
            if (column.Sortable) width += metrics.SmallIconSize;
            string longest = "";
            for (int r = 0; r < rows && width < 1024; r++)
            {
                string text = source.GetCell(r, c);
                if (text.Length > 160) { width = 1200; break; }
                if (text.AsSpan().IndexOfAnyExceptInRange(' ', '~') >= 0)
                    width = Math.Max(width, MeasureText(text, available).Width);
                else if (text.Length > longest.Length) longest = text;
            }
            if (longest.Length > 0) width = Math.Max(width, MeasureText(longest, available).Width);
            slot.Demand = Math.Max(0, MathF.Ceiling(width + 2 * metrics.FieldPadding + 3) - slot.Minimum);
        }
    }

    private void Distribute(float available)
    {
        float extra = available;
        int flexible = 0;
        foreach (var slot in _slots)
        {
            extra -= Width(slot);
            if (!Fixed(slot) && CanFill(slot)) flexible++;
        }

        foreach (var slot in _slots)
        {
            if (Fixed(slot)) continue;
            float width = Width(slot);
            if (extra > 0 && CanFill(slot) && flexible > 0)
                width += MathF.Floor(extra / flexible);
            if (slot.Applied != width) slot.Column.Width = slot.Applied = width;
        }

        float Width(Slot slot) => slot.Minimum + Math.Min(slot.Demand, Math.Max(0, 320 - slot.Minimum));
        bool Fixed(Slot slot) => slot.Manual.HasValue || slot.Index < _anchored;
        bool CanFill(Slot slot) => FillColumn >= 0 ? slot.Index == FillColumn : slot.Index >= CompactColumns;
    }
}
