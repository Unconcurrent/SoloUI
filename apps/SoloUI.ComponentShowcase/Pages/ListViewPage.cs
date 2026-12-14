using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The ListView page: ten million keyed rows with a status line for the selection and activation.</summary>
internal static class ListViewPage
{
    public static Control Create()
    {
        var status = new Label { Text = "Nothing selected." };
        var list = new ListView { Dock = Edges.Fill, Items = new Numbers(), SelectionMode = SelectionMode.Multiple };
        list.SelectionChanged += (_, _) =>
        {
            status.Text = list.SelectedCount.ToString("N0", CultureInfo.CurrentCulture) + " selected in "
                + list.SelectedRanges.Count.ToString(CultureInfo.CurrentCulture) + " runs.";
            return default;
        };
        list.ItemActivated += (_, e) =>
        {
            status.Text = "Activated row " + e.Index.ToString("N0", CultureInfo.CurrentCulture) + ".";
            return default;
        };

        var inspect = new MenuItem("Show item");
        inspect.Click += (_, args) =>
        {
            if (args.ItemTarget is { } target && target.TryResolve(out int? index) && index is int current)
            {
                status.Text = target.Source.GetText(current);
            }
            return default;
        };
        var menu = new ContextMenu { Controls = [inspect] };
        ItemMenuExample.Use(list, menu);

        return new Panel
        {
            Padding = new(16),
            Controls = [new StackPanel { Dock = Edges.Bottom, Padding = new(0, 8, 0, 0), Controls = [status] }, list],
        };
    }

    // Rows made from their position: reading one costs nothing, so only the view's own work shows.
    private sealed class Numbers : ItemSource, IItemOrderSnapshot
    {
        public override int Count => 10_000_000;

        public override bool HasKeys => true;

        public override string GetText(int index) => "Item " + index.ToString("N0", CultureInfo.CurrentCulture);

        public override long GetKey(int index) => index;

        public override int IndexOfKey(long key) => key >= 0 && key < Count ? (int)key : -1;

        public override IItemOrderSnapshot GetOrderSnapshot() => this;

        // Every row starts with "Item ", so a prefix finds its row directly instead of reading ten million.
        public override int FindPrefix(string prefix, int start, int count)
        {
            ArgumentNullException.ThrowIfNull(prefix);
            const string Lead = "Item ";
            if (Lead.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            {
                return start;
            }

            return prefix.StartsWith(Lead, StringComparison.CurrentCultureIgnoreCase)
                && int.TryParse(prefix.AsSpan(Lead.Length), NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var number)
                && number >= start && number < start + count
                    ? number
                    : -1;
        }
    }
}
