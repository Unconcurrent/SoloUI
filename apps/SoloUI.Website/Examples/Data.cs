using SoloUI;
using SoloUI.Controls;

static class DataExample
{
    [STAThread]
    public static void Main()
    {
        using var app = new Application();
        using var window = Create();
        var run = app.Run(window);
        if (!run.IsSuccess) throw run.Error;
    }

    public static Window Create(int width = 542) => new()
    {
        Title = "Inventory",
        Size = new(width, 284),
        Padding = new(18),
        Controls = [CreateTable(width)],
    };

    internal static TableView CreateTable(int width)
    {
        var records = new Inventory();
        float room = width - 50;
        var number = Column("Record",
            room * .53f);
        var stock = Column("Stock",
            room * .47f);
        var table = new TableView
        {
            Items = records.CreateView(),
            Columns =
            [
                number.Bind(records.Number),
                stock.Bind(records.Stock),
            ],
            Dock = Edges.Fill,
        };
        return table;
    }

    static TableColumn Column(string caption, float width) =>
        new(caption) { Width = width, Sortable = false };

    sealed class Inventory : TableRecordSource, IItemOrderSnapshot
    {
        public Inventory()
        {
            Number = new(this, key => key + 1, n => $"{n:0000000}");
            Stock = new(this, key => key * 17 % 213, n => $"{n} units");
        }

        public TableField<long> Number { get; }
        public TableField<long> Stock { get; }
        public int Count => 1_000_000;
        public long GetKey(int index) => index;
        public int IndexOfKey(long key) =>
            (ulong)key < (ulong)Count ? (int)key : -1;
        protected override IItemOrderSnapshot GetInitialOrder() => this;
        protected override string GetRecordText(long key) =>
            Number.Read(key).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
