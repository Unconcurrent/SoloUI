using System.Drawing;
using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

internal static partial class PrimitiveEditors
{
    internal static void Register(DesignCatalog catalog)
    {
        catalog.RegisterEditor(static () =>
        {
            var box = new CheckBox();
            return new CellEditorBinding<bool>(box, new BooleanDraft(box));
        });
        catalog.RegisterEditor(static () => Number<int>(
            static value => value.ToString(CultureInfo.InvariantCulture), Integer, StepInteger));
        catalog.RegisterEditor(static () => Number<float>(
            static value => value.ToString("R", CultureInfo.InvariantCulture), Single, StepSingle));
        catalog.RegisterEditor(static () => Text(
            static (PointF value) => FormattableString.Invariant($"{value.X:R}, {value.Y:R}"),
            static (string text, out PointF value) =>
            {
                bool parsed = Pair(text, out float x, out float y);
                value = new(x, y);
                return parsed;
            }));
        catalog.RegisterEditor(static () => Text(
            static (SizeF value) => FormattableString.Invariant($"{value.Width:R}, {value.Height:R}"),
            static (string text, out SizeF value) =>
            {
                bool parsed = Pair(text, out float width, out float height);
                value = new(width, height);
                return parsed;
            }));
        catalog.RegisterEditor(static () => Number(
            static (int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            static (string text, out int? value) =>
            {
                value = null;
                if (string.IsNullOrWhiteSpace(text)) { return true; }
                if (!Integer(text, out int index)) { return false; }
                value = index;
                return true;
            }, static (int? value, int steps) => StepInteger(value ?? 0, steps)));
        RegisterChoice(catalog, SelectionMode.None, SelectionMode.One, SelectionMode.Multiple);
        RegisterChoice(catalog, Alignment.Start, Alignment.Center, Alignment.End, Alignment.Stretch);
        RegisterChoice(catalog, DateCalendar.ProlepticGregorian, DateCalendar.ProlepticJulian, DateCalendar.HistoricalGregorian);
        RegisterOrdinaryValues(catalog);
        RegisterAppearance(catalog);
    }

    private static void RegisterChoice<T>(DesignCatalog catalog, params T[] values) where T : struct, Enum
    {
        catalog.RegisterEditor(() =>
        {
            var choice = new ComboBox { Items = values.Select(value => value.ToString()).ToArray() };
            return new CellEditorBinding<T>(choice, new ChoiceDraft<T>(choice, values));
        });
    }

    private sealed class ChoiceDraft<T>(ComboBox choice, T[] values) : ICellEditor<T>
    {
        private T _accepted = default!;
        public T Value { get => _accepted; set { _accepted = value; Cancel(); } }
        public string ErrorText { get => choice.ErrorText; set => choice.ErrorText = value; }
        public bool IsBusy => choice.IsBusy;

        public async ValueTask<Result<T, Exception>> CommitAsync(CancellationToken cancellationToken = default)
        {
            var result = await choice.CommitAsync(cancellationToken);
            if (!result.IsSuccess) { return new(result.Error); }
            if (choice.SelectedIndex < 0) { return new(new InvalidOperationException("Choose a value.")); }
            _accepted = values[choice.SelectedIndex];
            return new(_accepted);
        }

        public void Cancel() => choice.SelectedIndex = Array.IndexOf(values, _accepted);
    }

    private static CellEditorBinding<T> Text<T>(Func<T, string> format, TryParse<T> parse,
        string invalidMessage = "Enter a value in the displayed format.")
    {
        var field = new TextBox();
        return new(field, new ParsedDraft<T>(field, format, parse, invalidMessage));
    }

    private static CellEditorBinding<T> Number<T>(Func<T, string> format, TryParse<T> parse, Func<T, int, T> step,
        string invalidMessage = "Enter a valid number.")
    {
        var field = new NumericBox((input, steps) =>
        {
            if (parse(input.Text, out T value))
            {
                input.ErrorText = string.Empty;
                input.Text = format(step(value, steps));
            }
            else { input.ErrorText = invalidMessage; }
        });
        return new(field, new ParsedDraft<T>(field, format, parse, invalidMessage));
    }

    private static int StepInteger(int value, int steps) => (int)Math.Clamp((long)value + steps, int.MinValue, int.MaxValue);
    private static float StepSingle(float value, int steps) => Math.Clamp(value + steps, -float.MaxValue, float.MaxValue);

    private static bool Integer(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && !text.Contains('\0', StringComparison.Ordinal);

    private static bool Single(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value) && !text.Contains('\0', StringComparison.Ordinal);

    private static bool Pair(string text, out float first, out float second)
    {
        first = second = 0;
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 2 && Single(parts[0], out first) && Single(parts[1], out second);
    }

    private delegate bool TryParse<T>(string text, out T value);

    private sealed class ParsedDraft<T>(TextField input, Func<T, string> format, TryParse<T> parse, string invalidMessage)
        : ICellEditor<T>, IInspectorDraft<T>
    {
        public T Value
        {
            get => Accepted.Value;
            set
            {
                Accepted = new(value);
                input.Text = format(value);
            }
        }

        private ValueHolder<T> Accepted { get; set; }
        public string ErrorText { get => input.ErrorText; set => input.ErrorText = value; }
        public bool IsBusy => input.IsBusy;

        public ValueTask<Result<T, Exception>> CommitAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new(new Result<T, Exception>(new OperationCanceledException(cancellationToken)));
            }
            try
            {
                if (!parse(input.Text, out T value))
                {
                    return new(new Result<T, Exception>(new FormatException(invalidMessage)));
                }
                Accepted = new(value);
                return new(new Result<T, Exception>(value));
            }
            catch (ArgumentException failure)
            {
                return new(new Result<T, Exception>(failure));
            }
        }

        public void Cancel() => input.Text = format(Accepted.Value);

        void IInspectorDraft<T>.Accept(T value)
        {
            Accepted = new(value);
            InspectorDraftText.Accept(input, format(value),
                parse(input.Text, out T draft) && EqualityComparer<T>.Default.Equals(draft, value));
        }

        private readonly record struct ValueHolder<TValue>(TValue Value);
    }

    private sealed class BooleanDraft(CheckBox box) : ICellEditor<bool>
    {
        private bool _accepted;
        public bool Value { get => _accepted; set { _accepted = value; box.IsChecked = value; } }
        public string ErrorText { get => box.ErrorText; set => box.ErrorText = value; }
        public bool IsBusy => box.IsBusy;
        public ValueTask<Result<bool, Exception>> CommitAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new(new Result<bool, Exception>(new OperationCanceledException(cancellationToken)));
            }
            _accepted = box.IsChecked == true;
            return new(new Result<bool, Exception>(_accepted));
        }
        public void Cancel() => box.IsChecked = _accepted;
    }
}
