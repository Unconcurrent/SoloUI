using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

internal static class HistoricalDatesPage
{
    private const DateCalendar _calendar = DateCalendar.HistoricalGregorian;

    internal static TableView Create()
    {
        var records = new HistoricalRecords();
        return new TableView
        {
            Dock = Edges.Fill,
            Items = records.CreateView(),
            Columns =
            [
                new TableColumn("Example") { Width = 170, Sortable = false }.Bind(records.Name),
                new TableColumn("Historical date") { Width = 160, Sortable = false }.Bind(records.Date, static (_, _, _) =>
                {
                    var editor = new DatePicker { CalendarMode = _calendar, Culture = CultureInfo.GetCultureInfo("en-GB") };
                    return new(editor, editor);
                }),
            ],
        };
    }

    private static string Format(ContinuousDateOnly value)
    {
        var date = value.GetComponents(_calendar);
        string label = FormattableString.Invariant($"{date.Day:D2}/{date.Month:D2}/{date.Year:D4}");
        return date.Era == DateEra.BeforeChrist ? label + " BC" : label;
    }

    private sealed class HistoricalRecords : TableRecordSource, IItemOrderSnapshot
    {
        private readonly Record[] _records =
        [
            new(104, "Era boundary example", ContinuousDateOnly.FromComponents(new(DateEra.BeforeChrist, 1, 12, 31), _calendar).Value),
            new(615, "October 1582 cutover", ContinuousDateOnly.FromComponents(new(DateEra.AnnoDomini, 1582, 10, 4), _calendar).Value),
        ];

        internal HistoricalRecords()
        {
            Name = new(this, key => _records[IndexOfKey(key)].Name, static value => value);
            Date = new(this, key => _records[IndexOfKey(key)].Date, Format, Save);
        }

        internal TableField<string> Name { get; }
        internal TableField<ContinuousDateOnly> Date { get; }
        public int Count => _records.Length;
        public long GetKey(int index) => _records[index].Key;

        public int IndexOfKey(long key)
        {
            for (int index = 0; index < _records.Length; index++)
            {
                if (_records[index].Key == key) { return index; }
            }
            return -1;
        }

        protected override IItemOrderSnapshot GetInitialOrder() => this;
        protected override string GetRecordText(long recordKey) => Name.Read(recordKey);

        private ValueTask<Result<Exception>> Save(long key, ContinuousDateOnly value, CancellationToken cancellationToken)
        {
            int index = IndexOfKey(key);
            _records[index] = _records[index] with { Date = value };
            return default;
        }

        private readonly record struct Record(long Key, string Name, ContinuousDateOnly Date);
    }
}
