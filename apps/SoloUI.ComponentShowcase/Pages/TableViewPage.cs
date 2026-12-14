using System.Globalization;
using System.Collections.ObjectModel;
using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>A million shared inventory records in independently ordered views.</summary>
internal static class TableViewPage
{
    public static Control Create()
    {
        var inventory = new Inventory();
        return new SplitView
        {
            FixedPane = FixedPane.First,
            SplitterPosition = 170,
            First = TreeViewPage.Create(),
            Second = new TabView
            {
                Pages =
                [
                    new TabPage
                    {
                        Text = "Inventory",
                        Content = new Panel { UseThemeBackground = true, Controls = [CreateTable(inventory)] },
                    },
                    new TabPage
                    {
                        Text = "Independent view",
                        Content = new Panel { UseThemeBackground = true, Controls = [CreateTable(inventory)] },
                    },
                    new TabPage { Text = "Historical dates", Content = HistoricalDatesPage.Create() },
                ],
            },
        };
    }

    private static TableView CreateTable(Inventory inventory) => new()
    {
        Dock = Edges.Fill,
        Items = inventory.CreateView(),
        SelectionMode = SelectionMode.Multiple,
        Columns =
        [
            new TableColumn("Part") { Width = 156 }.Bind(inventory.Name),
            new TableColumn("Quantity") { Alignment = Alignment.End }.Bind(inventory.Quantity, static (_, _, _) =>
            {
                var editor = new NumericBox { Minimum = 0, Maximum = 10_000 };
                return new(editor, editor);
            }),
            new TableColumn("Shelf").Bind(inventory.Shelf, static (_, _, _) =>
            {
                var editor = new ComboBox { Editable = true, Items = Inventory.Shelves };
                return new(editor, editor);
            }),
        ],
    };

    private sealed class Inventory : TableRecordSource
    {
        private const int _count = 1_000_000;
        private readonly Dictionary<long, decimal> _quantities = [];
        private readonly Dictionary<long, string> _shelves = [];
        private static readonly Order _initial = new();
        internal static ReadOnlyCollection<string> Shelves { get; } = Array.AsReadOnly(new[] { "A", "B", "C", "D" });

        internal Inventory()
        {
            Name = new(this, ReadName, static value => value);
            Quantity = new(this, key => ReadQuantity(_quantities, key), FormatQuantity,
                (key, value, _) => { _quantities[key] = value; return default; });
            Shelf = new(this, key => ReadShelf(_shelves, key), static value => value,
                (key, value, _) => { _shelves[key] = value; return default; });
        }

        // Keep a bounded page for sequential reads. A sorted view can jump among unrelated
        // records, so a random lookup prepares only that one name.
        private readonly string[] _names = new string[256];
        private readonly string?[] _counts = new string?[10_001];
        private NumberFormatInfo? _format;
        private long _previousKey = -1;
        private long _page = -1;

        private string ReadName(long key)
        {
            long page = key / _names.Length;
            bool sequential = Math.Abs(key - _previousKey) == 1;
            _previousKey = key;
            if (_page != page)
            {
                if (!sequential) { return FormatName(key); }
                long start = page * _names.Length;
                int count = (int)Math.Min(_names.Length, _count - start);
                for (int i = 0; i < count; i++)
                {
                    _names[i] = FormatName(start + i);
                    FormatQuantity(ReadQuantity(_quantities, start + i));
                }
                _page = page;
            }
            return _names[key % _names.Length];
        }

        private static string FormatName(long key) =>
            string.Create(CultureInfo.InvariantCulture, $"Part {PartNumber(key):D7}");

        private string FormatQuantity(decimal value)
        {
            var format = NumberFormatInfo.CurrentInfo;
            if (!ReferenceEquals(format, _format))
            {
                Array.Clear(_counts);
                _format = format;
            }
            if (value < 0 || value >= _counts.Length || value != decimal.Truncate(value)) { return value.ToString("N0", format); }
            return _counts[(int)value] ??= value.ToString("N0", format);
        }

        internal TableField<string> Name { get; }
        internal TableField<decimal> Quantity { get; }
        internal TableField<string> Shelf { get; }
        protected override IItemOrderSnapshot GetInitialOrder() => _initial;
        protected override string GetRecordText(long recordKey) => Name.Read(recordKey);

        protected override async ValueTask<Result<IItemOrderSnapshot, Exception>> QuerySortAsync(
            IItemOrderSnapshot current, TableField field, SortDirection direction, CancellationToken cancellationToken)
        {
            if (direction == SortDirection.None) { return new(_initial); }
            var quantity = field == Quantity ? new Dictionary<long, decimal>(_quantities) : null;
            var shelves = field == Shelf ? new Dictionary<long, string>(_shelves) : null;
            var proposed = await Task.Run(() => MakeOrder(current, direction, quantity, shelves)).ConfigureAwait(true);
            return cancellationToken.IsCancellationRequested
                ? new(new OperationCanceledException(cancellationToken)) : new(proposed);
        }

        private static Order MakeOrder(IItemOrderSnapshot current, SortDirection direction,
            Dictionary<long, decimal>? quantity, Dictionary<long, string>? shelves)
        {
            var keys = new int[current.Count];
            for (var index = 0; index < keys.Length; index++) { keys[index] = (int)current.GetKey(index); }
            Comparison<int> comparison = quantity is not null
                ? (left, right) => ReadQuantity(quantity, left).CompareTo(ReadQuantity(quantity, right))
                : shelves is not null
                    ? (left, right) => string.CompareOrdinal(ReadShelf(shelves, left), ReadShelf(shelves, right))
                    : static (left, right) => PartNumber(left).CompareTo(PartNumber(right));
            Array.Sort(keys, (left, right) =>
            {
                var result = comparison(left, right);
                if (result == 0) { return left.CompareTo(right); }
                return direction == SortDirection.Descending ? -Math.Sign(result) : result;
            });
            var positions = new int[_count];
            for (var index = 0; index < keys.Length; index++) { positions[keys[index]] = index; }
            return new(keys, positions);
        }

        private static int PartNumber(long key) => (int)((key * 7_919) % 1_000_003);
        private static decimal ReadQuantity(Dictionary<long, decimal> overrides, long key) =>
            overrides.TryGetValue(key, out var value) ? value : (key * 104_729) % 10_000;
        private static string ReadShelf(Dictionary<long, string> overrides, long key) =>
            overrides.TryGetValue(key, out var value) ? value : Shelves[(int)(key % Shelves.Count)];

        private sealed class Order(int[]? keys = null, int[]? positions = null) : IItemOrderSnapshot
        {
            public int Count => keys?.Length ?? _count;
            public long GetKey(int index) => keys is null ? index : keys[index];
            public int IndexOfKey(long key) => key >= 0 && key < _count ? positions is null ? (int)key : positions[(int)key] : -1;
        }
    }
}
