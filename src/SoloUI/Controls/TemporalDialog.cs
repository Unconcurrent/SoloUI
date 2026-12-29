using System.Globalization;

namespace SoloUI.Controls;

internal sealed class TemporalDialog : Dialog
{
    private readonly Type _type;
    private readonly DatePicker? _calendar;
    private readonly NumericBox? _days, _hours, _minutes, _seconds, _zoneHours, _zoneMinutes;
    private readonly ComboBox? _sign, _kind;
    private readonly Label _preview = new() { Dock = Edges.Fill, VerticalTextAlignment = Alignment.Center };
    private readonly DateTime? _original;
    internal object? Selection { get; private set; }

    internal TemporalDialog(Type type, object? value)
    {
        _type = type;
        _original = value as DateTime?;
        bool duration = type == typeof(TimeSpan);
        bool offset = type == typeof(DateTimeOffset);
        bool hasDate = !duration && type != typeof(TimeOnly);
        bool hasTime = type != typeof(DateOnly);
        var date = value switch
        {
            DateOnly day => day.ToDateTime(TimeOnly.MinValue),
            DateTimeOffset instant => instant.DateTime,
            DateTime stamp => stamp,
            _ => DateTime.Today
        };
        var clock = value switch
        {
            TimeSpan elapsed => elapsed,
            TimeOnly time => time.ToTimeSpan(),
            _ => date.TimeOfDay
        };
        Title = duration ? Strings.EditDuration : hasDate ? hasTime ? Strings.ChooseDateTime : Strings.ChooseDate : Strings.ChooseTime;
        Size = new(442, 152 + (hasDate ? 68 : 0) + (hasTime ? 68 : 0) + (offset || duration ? 68 : 0));
        MinimumSize = Size;
        Controls.Add(new Label
        {
            Text = Title,
            Dock = Edges.Top,
            Font = new("Inter", 18, 600),
            Size = new(0, 34)
        });
        if (hasDate)
        {
            _calendar = new DatePicker { CalendarMode = DateCalendar.ProlepticGregorian };
            ((ICellEditor<ContinuousDateOnly>)_calendar).Value = ContinuousDateOnly.FromDateTime(date);
            if (type == typeof(DateTime))
            {
                _kind = Choice([Strings.Unspecified, "UTC", Strings.Local], (int)date.Kind);
                Row((Strings.Date, _calendar, 224), (Strings.Kind, _kind, 160));
            }
            else Row((Strings.Date, _calendar, 384));
        }
        if (duration)
        {
            _days = Number(Math.Abs(clock.Days), TimeSpan.MaxValue.Days);
            _sign = Choice([Strings.Positive, Strings.Negative], clock < TimeSpan.Zero ? 1 : 0);
            Row((Strings.Sign, _sign, 148), (Strings.Days, _days, 236));
        }
        if (hasTime)
        {
            _hours = Number(Math.Abs(clock.Hours), 23);
            _minutes = Number(Math.Abs(clock.Minutes), 59);
            var seconds = Math.Abs(clock.Ticks % TimeSpan.TicksPerMinute) / (decimal)TimeSpan.TicksPerSecond;
            _seconds = Number(seconds, 59.9999999m, 7);
            Row((Strings.Hours, _hours, 104), (Strings.Minutes, _minutes, 104), (Strings.Seconds, _seconds, 176));
        }
        if (offset)
        {
            var zone = (value as DateTimeOffset?)?.Offset ?? TimeSpan.Zero;
            _sign = Choice(["UTC +", "UTC −"], zone < TimeSpan.Zero ? 1 : 0);
            _zoneHours = Number(Math.Abs(zone.Hours), 14);
            _zoneMinutes = Number(Math.Abs(zone.Minutes), 59);
            Row((Strings.Offset, _sign, 136), (Strings.Hours, _zoneHours, 124), (Strings.Minutes, _zoneMinutes, 124));
        }
        var apply = new Button { Text = Strings.Apply, Style = ButtonStyle.Primary, Dock = Edges.Right, Size = new(106, 32) };
        var cancel = new Button
        {
            Text = Strings.Cancel,
            Style = ButtonStyle.Secondary,
            Dock = Edges.Right,
            Size = new(100, 32),
            Margin = new(8, 0)
        };
        apply.Click += (_, _) =>
        {
            UpdatePreview();
            if (Selection != null) DialogResult = DialogResult.OK;
            return default;
        };
        DefaultButton = apply;
        CancelButton = cancel;
        Controls.Add(new Panel { Dock = Edges.Bottom, Size = new(0, 32), Controls = [apply, cancel] });
        Controls.Add(_preview);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        try
        {
            Selection = ReadSelection();
            _preview.Text = Selection switch
            {
                DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateTimeOffset instant => instant.UtcDateTime.ToString("yyyy-MM-dd  HH:mm:ss.FFFFFFF 'UTC'", CultureInfo.InvariantCulture),
                DateTime stamp => stamp.ToString("yyyy-MM-dd  HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + "  " +
                    (_kind?.Items[(int)stamp.Kind] ?? ""),
                TimeOnly clock => clock.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
                TimeSpan span => span.ToString("c", CultureInfo.InvariantCulture),
                _ => ""
            };
        }
        catch (Exception error) when (error is ArgumentException or OverflowException or FormatException)
        {
            Selection = null;
            _preview.Text = error is FormatException ? error.Message : Strings.TemporalRange;
        }
        _preview.ToolTipText = _preview.Text;
    }

    private static ComboBox Choice(string[] items, int selected) => new() { Items = items, SelectedIndex = selected };

    private static NumericBox Number(decimal value, decimal maximum, int digits = 0)
    {
        var field = new NumericBox(StepPart)
        {
            Culture = CultureInfo.InvariantCulture,
            Minimum = 0,
            Maximum = maximum,
            MaximumDecimalDigits = digits
        };
        // Keep the draft on blur. Apply validates all parts before accepting any of them.
        ((ICellEditor<decimal>)field).Value = value;
        return field;
    }

    private static bool TryRead(NumericBox field, out decimal part) =>
        decimal.TryParse(field.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out part)
        && part >= field.Minimum && part <= field.Maximum && decimal.Round(part, field.MaximumDecimalDigits) == part;

    private static void StepPart(NumericBox field, int steps)
    {
        if (TryRead(field, out decimal part))
            field.Value = Math.Clamp(part + steps * field.Step, field.Minimum, field.Maximum);
    }

    private static decimal Read(NumericBox field)
    {
        if (!TryRead(field, out decimal part))
            throw new FormatException($"{field.Name} · {Strings.TemporalPartRange} (0–{field.Maximum})");
        return part;
    }

    private void Row(params (string Name, TextField Field, int Width)[] fields)
    {
        var row = new Panel { Dock = Edges.Top, Size = new(0, 68) };
        foreach (var (label, field, width) in fields)
        {
            field.Name = label;
            if (field is ComboBox choice) choice.SelectionChanged += (_, _) => { UpdatePreview(); return default; };
            else field.TextChanged += (_, _) => { UpdatePreview(); return default; };
            field.Dock = Edges.Fill;
            bool last = field == fields[^1].Field;
            row.Controls.Add(new Panel
            {
                Dock = last ? Edges.Fill : Edges.Left,
                Size = new(width, 0),
                Padding = new(0, 0, last ? 0 : 10, 10),
                Controls = [new Label { Text = label, Dock = Edges.Top, Size = new(0, 24) }, field]
            });
        }
        Controls.Add(row);
    }

    private object ReadSelection()
    {
        DateOnly day = default;
        if (_calendar != null)
        {
            if (!_calendar.ParseDraft().TryGetValue(out var civil) || !civil.ToDateOnly().TryGetValue(out day))
                throw new FormatException(Strings.CivilDateRange);
            if (_type == typeof(DateOnly)) return day;
        }
        if (_hours == null || _minutes == null || _seconds == null) throw new InvalidOperationException();
        decimal days = _days == null ? 0 : Read(_days);
        decimal ticks = (days * 24 + Read(_hours)) * TimeSpan.TicksPerHour +
            Read(_minutes) * TimeSpan.TicksPerMinute + Read(_seconds) * TimeSpan.TicksPerSecond;
        int sign = _sign?.SelectedIndex == 1 ? -1 : 1;
        if (_type == typeof(TimeSpan)) return TimeSpan.FromTicks((long)(sign * ticks));
        var time = new TimeOnly((long)ticks);
        if (_type == typeof(TimeOnly)) return time;
        if (_kind != null)
        {
            var stamp = day.ToDateTime(time, (DateTimeKind)_kind.SelectedIndex);
            if (_original is { } original && original.Kind == stamp.Kind && original == stamp) return original;
            if (stamp.Kind == DateTimeKind.Local && TimeZoneInfo.Local.IsInvalidTime(stamp))
                throw new FormatException(Strings.LocalTimeGap);
            return stamp;
        }
        if (_zoneHours == null || _zoneMinutes == null) throw new InvalidOperationException();
        var offset = new TimeSpan((int)Read(_zoneHours), (int)Read(_zoneMinutes), 0);
        if (offset.TotalHours > 14) throw new FormatException(Strings.OffsetRange);
        return new DateTimeOffset(day.ToDateTime(time), sign < 0 ? -offset : offset);
    }
}
