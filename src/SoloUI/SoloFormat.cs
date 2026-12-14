using System.Globalization;

namespace SoloUI;

/// <summary>Formats stock control values with the host's number separators and date order.</summary>
public static class SoloFormat
{
    [ThreadStatic]
    private static NumberFormatInfo? _numbers;

    internal static bool BrowserLocale => OperatingSystem.IsBrowser() && Platform.Browser.BrowserInterop.Current is not null;

    internal static NumberFormatInfo Numbers(CultureInfo? culture)
    {
        if (culture is not null) { return culture.NumberFormat; }
        if (!OperatingSystem.IsBrowser() || !BrowserLocale) { return CultureInfo.CurrentCulture.NumberFormat; }
        return _numbers ??= BrowserNumbers(Platform.Browser.BrowserInterop.NumberSymbols());
    }

    private static NumberFormatInfo BrowserNumbers(string symbols)
    {
        var fields = symbols.Split('\u001f');
        var separator = fields[0];
        var group = fields[1];
        int percent = fields[5][0] - '0';
        return NumberFormatInfo.ReadOnly(new NumberFormatInfo
        {
            NumberDecimalSeparator = separator,
            NumberGroupSeparator = group,
            NegativeSign = fields[2],
            PositiveSign = fields[3],
            PercentSymbol = fields[4],
            PercentPositivePattern = percent,
            PercentNegativePattern = percent,
            PercentDecimalSeparator = separator,
            PercentGroupSeparator = group,
            NativeDigits = fields[6..],
        });
    }

    /// <summary>Writes a decimal with the host decimal separator into caller-owned storage.</summary>
    public static bool TryNumber(decimal value, Span<char> destination, out int written, CultureInfo? culture = null) =>
        value.TryFormat(destination, out written, provider: Numbers(culture));

    /// <summary>Formats a decimal using the same rules as a numeric field.</summary>
    public static string Number(decimal value, CultureInfo? culture = null)
    {
        Span<char> text = stackalloc char[64];
        return TryNumber(value, text, out int count, culture)
            ? new string(text[..count]) : value.ToString(Numbers(culture));
    }

    internal static string FieldNumber(decimal value, int minimum, CultureInfo? culture)
    {
        // Decimal keeps trailing zeroes in its scale. Trim only the fractional
        // part, preserving very small values without switching to exponents.
        var numbers = Numbers(culture);
        Span<char> buffer = stackalloc char[96];
        if (!value.TryFormat(buffer, out int count, provider: numbers))
        {
            return value.ToString("0." + new string('0', minimum) + new string('#', 28 - minimum), numbers);
        }
        int digits = value.Scale;
        while (digits > minimum && buffer[count - 1] == '0') { count--; digits--; }
        if (digits == 0 && minimum == 0 && value.Scale != 0) { count -= numbers.NumberDecimalSeparator.Length; }
        if (digits < minimum)
        {
            if (digits == 0)
            {
                string separator = numbers.NumberDecimalSeparator;
                if (separator.Length + minimum > buffer.Length - count) { return value.ToString("F" + minimum, numbers); }
                separator.AsSpan().CopyTo(buffer[count..]);
                count += separator.Length;
            }
            if (minimum - digits > buffer.Length - count) { return value.ToString("F" + minimum, numbers); }
            buffer.Slice(count, minimum - digits).Fill('0');
            count += minimum - digits;
        }
        return new string(buffer[..count]);
    }

    /// <summary>Reads a decimal using the same separators and signs as a numeric field.</summary>
    public static bool TryParseNumber(ReadOnlySpan<char> text, out decimal value, CultureInfo? culture = null) =>
        decimal.TryParse(text, NumberStyles.Number, Numbers(culture), out value);

    /// <summary>Formats a real number, using round-trip precision unless a format is supplied.</summary>
    public static string Real(double value, string? format = null, CultureInfo? culture = null)
    {
        var numbers = Numbers(culture);
        Span<char> text = stackalloc char[64];
        return value.TryFormat(text, out int count, format, numbers)
            ? new string(text[..count]) : value.ToString(format, numbers);
    }

    /// <summary>Formats a playback duration in minutes and seconds, adding total hours when needed.</summary>
    public static string Elapsed(TimeSpan time)
    {
        Span<char> buffer = stackalloc char[24];
        long seconds = time.Ticks / TimeSpan.TicksPerSecond;
        int start = buffer.Length;
        ulong magnitude = (ulong)Math.Abs(seconds);
        PutDigits(buffer, ref start, magnitude % 60, 2);
        buffer[--start] = ':';
        PutDigits(buffer, ref start, magnitude / 60 % 60, magnitude >= 3600 ? 2 : 1);
        if (magnitude >= 3600)
        {
            buffer[--start] = ':';
            PutDigits(buffer, ref start, magnitude / 3600, 1);
        }
        if (seconds < 0) { buffer[--start] = '-'; }
        return new string(buffer[start..]);
    }

    internal static void PutDigits(Span<char> buffer, ref int start, ulong magnitude, int width)
    {
        do
        {
            buffer[--start] = (char)('0' + (magnitude % 10));
            magnitude /= 10;
            width--;
        } while (magnitude != 0 || width > 0);
    }

    internal static string Timestamp(DateTimeOffset date, string? format, CultureInfo? culture)
    {
        if (culture is not null || format is not null || !OperatingSystem.IsBrowser() || !BrowserLocale)
        {
            return date.ToString(format ?? "g", culture ?? CultureInfo.CurrentCulture);
        }
        // The caller has already selected the display zone.
        return Platform.Browser.BrowserInterop.ShortTimestamp((date.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond);
    }
}
