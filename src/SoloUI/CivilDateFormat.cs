using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SoloUI;

internal sealed class CivilDateFormat
{
    [ThreadStatic]
    private static CivilDateFormat? _last;

    internal static CivilDateFormat For(CultureInfo? requested)
    {
        var culture = requested ?? (SoloFormat.BrowserLocale ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture);
        if (!culture.IsReadOnly) { return new(culture, false); }
        bool host = requested is null && (SoloFormat.BrowserLocale || culture.Name.Length > 0);
        if (_last is null || !ReferenceEquals(_last._culture, culture) || _last._host != host)
        {
            _last = new(culture, host);
        }
        return _last;
    }

    private readonly CultureInfo _culture;
    private readonly bool _host;
    private DateTimeFormatInfo? _calendar;
    private DateTimeFormatInfo? Gregorian => _calendar ??= GregorianFormat(_culture);
    private string[]? _genitiveNames;
    private string[]? _shortGenitiveNames;
    private readonly string[] _digits;
    private readonly bool _asciiDigits;
    private readonly Token[] _tokens;
    private Regex? _draft;
    private readonly bool _suffixEra;
    private string[]? _names;
    private string[]? Names => _host && OperatingSystem.IsBrowser() && SoloFormat.BrowserLocale
        ? _names ??= Platform.Browser.BrowserInterop.CalendarNames().Split('\u001f') : null;
    internal int FirstWeekday => Names is { } names && names[0].Length == 1
        ? names[0][0] - '0' : (int)(_host ? CultureInfo.CurrentCulture : _culture).DateTimeFormat.FirstDayOfWeek;
    internal string ShortDayName(int day) => Names is { } names
        ? names[day + 1] : _culture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)day);
    private string? _ad;
    private string AnnoDomini => _ad ??= (Names is { } names ? names[32] : Gregorian?.GetAbbreviatedEraName(1))
        is { Length: > 0 } name && name is not ("A" or "A.")
        ? name : Strings.DateAnnoDomini;
    private static string BeforeChrist => Strings.DateBeforeChrist;

    private CivilDateFormat(CultureInfo culture, bool host)
    {
        _culture = culture;
        _digits = SoloFormat.Numbers(host ? null : culture).NativeDigits;
        _asciiDigits = true;
        for (int i = 0; i < 10; i++)
        {
            if (_digits[i].Length != 1 || _digits[i][0] != '0' + i) { _asciiDigits = false; break; }
        }
        _host = host;
        // Explicit cultures may carry custom patterns. A system numeric pattern
        // needs no calendar data until a named month or an era is requested.
        if (host && HostPattern(culture.Name) is { Length: > 0 } pattern)
        {
            _tokens = ReadPattern(pattern, "/", true);
        }
        else
        {
            DateTimeFormatInfo local = Gregorian ?? culture.DateTimeFormat;
            _tokens = ReadPattern(local.ShortDatePattern, local.DateSeparator, Gregorian is not null);
        }
        int era = Array.FindIndex(_tokens, static token => token.Kind == 'g');
        _suffixEra = era < 0;
    }

    private static string? HostPattern(string locale)
    {
        if (OperatingSystem.IsBrowser() && Platform.Browser.BrowserInterop.Current is not null)
        {
            return Platform.Browser.BrowserInterop.ShortDatePattern(locale);
        }
        return OperatingSystem.IsWindows() ? Platform.Windows.WindowsDate.ShortPattern(locale) : null;
    }

    private Regex CreateDraftParser()
    {
        int era = Array.FindIndex(_tokens, static token => token.Kind == 'g');
        var (eraStart, eraEnd) = OptionalEraBounds(era);
        var inner = new StringBuilder(@"\A\s*");
        for (int index = 0; index < _tokens.Length; index++)
        {
            Token token = _tokens[index];
            if (index == eraStart) { inner.Append("(?:"); }
            if (token.Kind == '\0') { inner.Append(Regex.Escape(token.Text)); }
            else
            {
                string group = token.Kind switch
                {
                    'g' => EraPattern(),
                    'M' when token.Width >= 3 => @"(?<M>.{1,80}?)",
                    'y' => @"(?<y>[\p{Nd}\p{Co}\uD800-\uDFFF]{1,38})",
                    _ => "(?<" + token.Kind + @">[\p{Nd}\p{Co}\uD800-\uDFFF]{1,4})",
                };
                inner.Append(group);
            }
            if (index == eraEnd) { inner.Append(")?"); }
        }
        if (_suffixEra) { inner.Append(@"(?:\s+").Append(EraPattern()).Append(")?"); }
        inner.Append(@"\s*\z");
        return new Regex(inner.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(250));
    }

    internal string Format(CivilDateComponents label)
    {
        var text = new StringBuilder();
        foreach (Token token in _tokens)
        {
            text.Append(token.Kind switch
            {
                'd' => Number(label.Day, token.Width),
                'M' when token.Width >= 3 => MonthName(label.Month, abbreviated: token.Width == 3, genitive: true),
                'M' => Number(label.Month, token.Width),
                'y' => Number(label.Year, token.Width),
                'g' => EraName(label.Era),
                _ => token.Text,
            });
        }
        if (_suffixEra && label.Era == DateEra.BeforeChrist) { text.Append(' ').Append(BeforeChrist); }
        return text.ToString();
    }

    internal Result<ContinuousDateOnly, Exception> Parse(string text, DateCalendar mode)
    {
        Match match = MatchDraft(text);
        if (!match.Success || !ReadDigits(match.Groups["y"].ValueSpan, out ulong year, out _)
            || !ReadDigits(match.Groups["d"].ValueSpan, out ulong day, out int dayDigits) || dayDigits > 2)
        {
            return SyntaxFailure();
        }
        int month = ReadMonth(match.Groups["M"].ValueSpan);
        if (month < 0) { return SyntaxFailure(); }
        if (year > long.MaxValue)
        {
            return new(new DateConversionException(DateConversionFailure.DateOutOfRange,
                "The civil date is outside the signed day range."));
        }
        DateEra dateEra = match.Groups["bc"].Success ? DateEra.BeforeChrist : DateEra.AnnoDomini;
        var value = ContinuousDateOnly.FromComponents(new(dateEra, (long)year, month, (int)day), mode);
        return value.IsSuccess ? new(value.Value) : new(value.Error);
    }

    internal int ReadParts(string text, Span<DatePart> parts)
    {
        Match match = MatchDraft(text);
        if (!match.Success) { return 0; }
        int count = 0;
        foreach (Token token in _tokens)
        {
            if (token.Kind is not ('d' or 'M' or 'y')) { continue; }
            Group group = match.Groups[token.Kind.ToString()];
            parts[count++] = new(token.Kind, group.Index, group.Length, token.Kind == 'y' ? 19 : 2);
        }
        return count;
    }

    internal string Number(long value, int width = 1)
    {
        Span<char> text = stackalloc char[20];
        int start = text.Length;
        SoloFormat.PutDigits(text, ref start, (ulong)value, width);
        return LocalDigits(new string(text[start..]));
    }

    internal string LocalDigits(string ascii)
    {
        if (_asciiDigits) { return ascii; }
        var output = new StringBuilder(ascii.Length);
        foreach (char digit in ascii) { output.Append(_digits[digit - '0']); }
        return output.ToString();
    }

    internal bool ReadDigits(ReadOnlySpan<char> text, out ulong value, out int count)
    {
        value = 0;
        count = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            int digit = Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber ? (int)Rune.GetNumericValue(rune) : -1;
            if (digit < 0) { digit = Array.IndexOf(_digits, rune.ToString()); }
            if (digit < 0 || count == 19) { return false; }
            value = value * 10 + (uint)digit;
            count++;
        }
        return count != 0;
    }

    internal string MonthName(int month, bool abbreviated = false, bool genitive = false)
    {
        if (Names is { } names) { return names[(abbreviated ? 19 : 7) + month]; }
        if (genitive && Gregorian is { } format)
        {
            var forms = abbreviated ? _shortGenitiveNames ??= format.AbbreviatedMonthGenitiveNames
                : _genitiveNames ??= format.MonthGenitiveNames;
            if (forms[month - 1] is { Length: > 0 } form) { return form; }
        }
        string? name = abbreviated ? Gregorian?.GetAbbreviatedMonthName(month) : Gregorian?.GetMonthName(month);
        return string.IsNullOrEmpty(name) ? Number(month) : name;
    }

    internal string EraName(DateEra era) => era == DateEra.BeforeChrist ? BeforeChrist : AnnoDomini;

    private string EraPattern() => "(?:(?<bc>" + Regex.Escape(BeforeChrist) + @"|BC|B\.C\.)|"
        + Regex.Escape(AnnoDomini) + "|" + Regex.Escape(Strings.DateAnnoDomini) + @"|AD|A\.D\.)";

    private bool IsLabel(ReadOnlySpan<char> value, string label) =>
        _culture.CompareInfo.Compare(value, label, CompareOptions.IgnoreCase) == 0;

    private int ReadMonth(ReadOnlySpan<char> text)
    {
        if (ReadDigits(text, out ulong numeric, out int count) && count <= 2) { return (int)numeric; }
        if (Names is null && Gregorian is null) { return -1; }
        for (int month = 1; month <= 12; month++)
        {
            if (IsLabel(text, MonthName(month)) || IsLabel(text, MonthName(month, abbreviated: true))
                || IsLabel(text, MonthName(month, genitive: true))
                || IsLabel(text, MonthName(month, abbreviated: true, genitive: true)))
            {
                return month;
            }
        }
        return -1;
    }

    private Match MatchDraft(string text)
    {
        if (text.Length > 1024) { return Match.Empty; }
        try { return (_draft ??= CreateDraftParser()).Match(text); }
        catch (RegexMatchTimeoutException) { return Match.Empty; }
    }

    private static DateTimeFormatInfo? GregorianFormat(CultureInfo culture)
    {
        if (culture.DateTimeFormat.Calendar is GregorianCalendar) { return culture.DateTimeFormat; }
        if (culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is not { } gregorian) { return null; }
        var result = (DateTimeFormatInfo)culture.DateTimeFormat.Clone();
        result.Calendar = gregorian;
        return result;
    }

    private static int TokenEnd(string pattern, int start, char symbol)
    {
        int end = start + 1;
        if (symbol is '\'' or '"')
        {
            int close = pattern.IndexOf(symbol, end);
            if (close >= 0) { end = close + 1; }
        }
        else if (end < pattern.Length && (symbol == '\\' || (symbol == '%' && pattern[end] is 'd' or 'M' or 'y' or 'g')))
        {
            end++;
        }
        else if (symbol is 'd' or 'M' or 'y' or 'g')
        {
            while (end < pattern.Length && pattern[end] == symbol) { end++; }
        }
        return end;
    }

    private static Token[] ReadPattern(string pattern, string separator, bool namedMonths)
    {
        if (separator.Length == 0 || separator.All(char.IsDigit)) { separator = "/"; }
        List<Token> tokens = [];
        for (int start = 0, end; start < pattern.Length; start = end)
        {
            char symbol = pattern[start];
            end = TokenEnd(pattern, start, symbol);
            string value = pattern[start..end];
            if (value.Length >= 2 && symbol is '\'' or '"' or '\\')
            {
                AddLiteral(tokens, symbol == '\\' ? value[1..] : value[1..^1]);
                continue;
            }
            if (symbol == '%' && value.Length == 2) { value = value[1..]; symbol = value[0]; }
            if (symbol == 'd' && value.Length > 2) { continue; }
            if (symbol is not ('d' or 'M' or 'y' or 'g'))
            {
                AddLiteral(tokens, symbol == '/' ? separator : value);
                continue;
            }
            int width = symbol switch
            {
                'y' => 4,
                'M' when namedMonths => Math.Min(value.Length, 4),
                _ => Math.Min(value.Length, 2),
            };
            tokens.Add(new(symbol, width, ""));
        }
        if (tokens.Count(static token => token.Kind == 'd') == 1 && tokens.Count(static token => token.Kind == 'M') == 1
            && tokens.Count(static token => token.Kind == 'y') == 1 && tokens.Count(static token => token.Kind == 'g') <= 1
            && !HasAdjacentFields(tokens))
        {
            return [.. tokens];
        }
        var order = tokens.Where(static token => token.Kind is 'd' or 'M' or 'y')
            .Select(static token => token.Kind).Distinct().ToArray();
        if (order.Length != 3) { order = ['y', 'M', 'd']; }
        return [new(order[0], Width(order[0]), ""), new('\0', 0, separator), new(order[1], Width(order[1]), ""),
            new('\0', 0, separator), new(order[2], Width(order[2]), "")];
    }

    private (int First, int Last) OptionalEraBounds(int era)
    {
        if (era < 0) { return (-1, -1); }
        int first = era > 0 && _tokens[era - 1].Kind == '\0' ? era - 1 : era;
        bool nextLiteral = era + 1 < _tokens.Length && _tokens[era + 1].Kind == '\0';
        int last = nextLiteral && (first == era || first == 0 || era + 2 == _tokens.Length) ? era + 1 : era;
        return (first, last);
    }

    private static void AddLiteral(List<Token> tokens, string value)
    {
        if (value.Length == 0) { return; }
        if (tokens.Count > 0 && tokens[^1] is { Kind: '\0' } previous)
        {
            tokens[^1] = previous with { Text = previous.Text + value };
        }
        else { tokens.Add(new('\0', 0, value)); }
    }

    private static bool HasAdjacentFields(List<Token> tokens)
    {
        bool previousField = false;
        foreach (Token token in tokens)
        {
            if (token.Kind == '\0' && token.Text.All(char.IsDigit)) { continue; }
            if (previousField && token.Kind != '\0') { return true; }
            previousField = token.Kind != '\0';
        }
        return false;
    }

    private static int Width(char kind) => kind == 'y' ? 4 : 2;

    private static Result<ContinuousDateOnly, Exception> SyntaxFailure() =>
        new(new FormatException("The draft is not a valid date."));

    private readonly record struct Token(char Kind, int Width, string Text);
}

internal readonly record struct DatePart(char Kind, int Start, int Length, int Capacity);
