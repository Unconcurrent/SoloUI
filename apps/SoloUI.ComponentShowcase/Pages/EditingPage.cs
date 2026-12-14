using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal static class EditingPage
{
    internal static Control Create()
    {
        TextDocument notes = new("Packing list\nBring the printed invoice and the sample labels.");
        TextArea editor = new(notes) { VisibleLines = 4, ShowLineNumbers = true, Placeholder = "Order notes" };
        TextArea mirror = new(notes) { VisibleLines = 3, ReadOnly = true };
        TextBox secret = new() { Password = true, Placeholder = "Reference code" };
        SearchBox search = new() { Placeholder = "Find a word in the notes" };
        Label match = new();
        search.Search += (_, _) =>
        {
            string query = search.Text;
            match.Text = query.Length == 0 ? "" : notes.GetText().Contains(query, StringComparison.OrdinalIgnoreCase)
                ? "Found in the notes" : "No matching note";
            return default;
        };

        QuantityEditor quantity = new() { Value = 1 };
        DatePicker delivery = new();
        DatePicker historical = new() { CalendarMode = DateCalendar.HistoricalGregorian, Value = new(577734) };
        Label status = new();
        Button confirm = new() { Text = "Validate quantity" };
        confirm.Click += async (_, _) =>
        {
            var result = await quantity.CommitAsync();
            if (quantity.IsDisposed || status.IsDisposed) { return; }
            quantity.ErrorText = result.IsSuccess ? "" : result.Error.Message;
            status.Text = result.IsSuccess && delivery.Value.ToDateOnly().TryGetValue(out var date)
                ? $"Quantity {result.Value} for {date:d}" : "";
        };

        return new ScrollView
        {
            Dock = Edges.Fill,
            Padding = new(16),
            Content = new StackPanel
            {
                Spacing = 8,
                Controls =
                [
                    new Label { Text = "Order notes" }, editor, new Label { Text = "Read-only view of the same notes" }, mirror,
                    secret, search, match,
                    new Label { Text = "Hold a spinner arrow or the Up or Down key to adjust the value." },
                    new NumericBox { Name = "RepeatNumber", Minimum = 0, Maximum = 100, Value = 35 },
                    new Label { Text = "Quantity" }, quantity,
                    new Label { Text = "Delivery date" }, delivery, confirm, status,
                    new Label { Text = "Historical Gregorian date" }, historical,
                ],
            },
        };
    }

    private sealed class QuantityEditor : Control, ICellEditor<decimal>
    {
        private readonly TextBox _field = new() { Dock = Edges.Fill };
        private decimal _accepted;
        private bool _cancelled;

        internal QuantityEditor() => AddPart(_field, above: true);

        public decimal Value
        {
            get => _accepted;
            set
            {
                VerifyMutable();
                if (IsBusy) { throw new InvalidOperationException("Wait for the current draft to finish."); }
                _accepted = value;
                _cancelled = false;
                _field.Text = value.ToString(CultureInfo.CurrentCulture);
                _field.ErrorText = "";
            }
        }

        public string ErrorText { get => _field.ErrorText; set => _field.ErrorText = value; }

        public async ValueTask<Result<decimal, Exception>> CommitAsync(CancellationToken cancellationToken = default)
        {
            VerifyMutable();
            if (IsBusy) { throw new InvalidOperationException("A quantity validation is already pending."); }
            using var busy = EnterBusy();
            string text = _field.Text;
            long revision = _field.Document.Revision;
            await Task.Yield();
            if (_cancelled || IsDisposed || _field.Document.Revision != revision || cancellationToken.IsCancellationRequested)
            {
                return new(new OperationCanceledException(cancellationToken));
            }
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal parsed)
                || parsed != decimal.Truncate(parsed) || parsed is < 1 or > 10000)
            {
                return new(new FormatException("Quantity must be a whole number from 1 to 10,000."));
            }
            _accepted = parsed;
            return new(parsed);
        }

        public void Cancel()
        {
            VerifyMutable();
            _cancelled = true;
            _field.Text = _accepted.ToString(CultureInfo.CurrentCulture);
            _field.ErrorText = "";
        }

        protected override SizeF MeasureCore(SizeF available) => _field.Measure(available);

        protected override void ArrangeCore(SizeF size) => _field.Arrange(new RectangleF(PointF.Empty, size));
    }
}
