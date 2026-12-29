using System.Globalization;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal static class Temporal
{
    private static CultureInfo Invariant => CultureInfo.InvariantCulture;

    internal static bool IsTemporal(Model model) => model.Name is
        "DateTime" or "DateTimeOffset" or "DateOnly" or "TimeOnly" or "TimeSpan";

    internal static long Validate(Model type, string text)
    {
        long value = long.Parse(text, NumberStyles.Integer, Invariant);
        // Validate the actual codec, including invalid bit patterns that fit an Int64.
        _ = Decode(type, value);
        return value;
    }

    private static IFormattable Decode(Model type, long value) => type.Name switch
    {
        "DateTime" => DateTime.FromBinary(value),
        "DateTimeOffset" => DateTimeOffset.FromUnixTimeMilliseconds(value),
        "DateOnly" => DateOnly.FromDayNumber(checked((int)value)),
        "TimeOnly" => new TimeOnly(checked(value * TimeSpan.TicksPerMillisecond)),
        "TimeSpan" => TimeSpan.FromTicks(checked(value * TimeSpan.TicksPerMillisecond)),
        _ => throw new ArgumentException("Expected a temporal field.", nameof(type))
    };

    internal static bool TryParse(Model type, string text, out long stored)
    {
        stored = 0;
        switch (type.Name)
        {
            case "DateTime":
                var stamp = TemporalText.Parse<DateTime>(text);
                if (stamp.Kind == DateTimeKind.Local && TimeZoneInfo.Local.IsInvalidTime(stamp))
                    throw new FormatException("This local time falls in a daylight saving gap.");
                stored = stamp.ToBinary();
                break;
            case "DateTimeOffset":
                var instant = TemporalText.Parse<DateTimeOffset>(text);
                RequireMilliseconds(instant.Ticks);
                stored = instant.ToUnixTimeMilliseconds();
                break;
            case "DateOnly":
                stored = TemporalText.Parse<DateOnly>(text).DayNumber;
                break;
            case "TimeOnly":
                stored = RequireMilliseconds(TemporalText.Parse<TimeOnly>(text).Ticks);
                break;
            case "TimeSpan":
                stored = RequireMilliseconds(TemporalText.Parse<TimeSpan>(text).Ticks);
                break;
            default: return false;
        }
        return true;
    }

    private static long RequireMilliseconds(long ticks)
    {
        if (ticks % TimeSpan.TicksPerMillisecond != 0)
            throw new FormatException("SoloDB stores whole milliseconds. Use at most three fractional digits.");
        return ticks / TimeSpan.TicksPerMillisecond;
    }

    internal static bool TryFormat(Model type, string text, out string formatted)
    {
        formatted = "";
        if (!IsTemporal(type) || !long.TryParse(text, NumberStyles.Integer, Invariant, out long value)) return false;
        try
        {
            string format = type.Name switch
            {
                "TimeSpan" => "c",
                "DateTimeOffset" => "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                "TimeOnly" => "HH:mm:ss.fff",
                _ => "O"
            };
            formatted = Decode(type, value).ToString(format, Invariant);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or OverflowException) { return false; }
    }
}
