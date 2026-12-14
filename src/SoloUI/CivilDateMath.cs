namespace SoloUI;

internal static class CivilDateMath
{
    private const int _julianCycleDays = 1461;
    private const int _gregorianCycleDays = 146097;
    private const int _gregorianCenturyDays = 36524;
    private const int _julianEpochDay = -2;
    private const int _firstHistoricalGregorianDay = 577735;

    internal static Result<ContinuousDateOnly, DateConversionException> FromComponents(CivilDateComponents date, DateCalendar calendar)
    {
        ValidateCalendar(calendar);
        if (date.Era is not (DateEra.AnnoDomini or DateEra.BeforeChrist) || date.Year < 1
            || date.Month is < 1 or > 12 || date.Day < 1)
        {
            return InvalidComponents();
        }

        // Astronomical year zero is the leap year labeled 1 BC.
        long year = YearIndex(date);
        bool julian = UsesJulian(year, date.Month, date.Day, calendar);
        bool leap = IsLeapYear(year, julian);
        if (date.Day > MonthLength(date.Month, leap)) { return InvalidComponents(); }
        if (calendar == DateCalendar.HistoricalGregorian && year == 1582 && date.Month == 10 && date.Day is >= 5 and <= 14)
        {
            return new(new DateConversionException(DateConversionFailure.HistoricalGap, "October 5 through 14, 1582 are skipped."));
        }

        Int128 day = StartOfMonth(year, date.Month, julian) + date.Day - 1;
        if (day < long.MinValue || day > long.MaxValue)
        {
            return new(new DateConversionException(DateConversionFailure.DateOutOfRange,
                "The civil date is outside the signed day range."));
        }
        return new(new ContinuousDateOnly((long)day));
    }

    internal static CivilDateComponents GetComponents(long day, DateCalendar calendar)
    {
        ValidateCalendar(calendar);
        bool julian = calendar == DateCalendar.ProlepticJulian
            || (calendar == DateCalendar.HistoricalGregorian && day < _firstHistoricalGregorianDay);
        Int128 days = julian ? (Int128)day - _julianEpochDay : day;
        int cycleDays = julian ? _julianCycleDays : _gregorianCycleDays;
        long cycle = (long)FloorDivide(days, cycleDays);
        int remaining = (int)(days - (Int128)cycle * cycleDays);
        long year = cycle * (julian ? 4 : 400) + 1;

        // The final day of a Gregorian cycle belongs to its fourth century.
        if (!julian)
        {
            int centuries = Math.Min(remaining / _gregorianCenturyDays, 3);
            remaining -= centuries * _gregorianCenturyDays;
            year += 100 * centuries;
        }
        int fourYears = remaining / _julianCycleDays;
        remaining -= fourYears * _julianCycleDays;
        year += 4 * fourYears;
        int years = Math.Min(remaining / 365, 3);
        year += years;
        remaining -= 365 * years;

        bool leap = IsLeapYear(year, julian);
        int month = 1;
        int length = MonthLength(month, leap);
        while (remaining >= length)
        {
            remaining -= length;
            length = MonthLength(++month, leap);
        }
        return CivilLabel(year, month, remaining + 1);
    }

    internal static long YearIndex(CivilDateComponents date) => date.Era == DateEra.AnnoDomini ? date.Year : 1 - date.Year;

    internal static CivilDateComponents CivilLabel(long year, int month = 1, int day = 1) => year >= 1
        ? new(DateEra.AnnoDomini, year, month, day)
        : new(DateEra.BeforeChrist, 1 - year, month, day);

    internal static long MonthIndex(CivilDateComponents date) => YearIndex(date) * 12 + date.Month - 1;

    internal static long CenturyIndex(CivilDateComponents date) => FloorQuotient(YearIndex(date) - 1, 100);

    internal static long FloorQuotient(long value, int divisor) => value / divisor - (value % divisor < 0 ? 1 : 0);

    internal static (long Year, int Month) FromMonthIndex(long month)
    {
        long year = FloorQuotient(month, 12);
        return (year, (int)(month - year * 12) + 1);
    }

    internal static Int128 StartOfMonth(long year, int month, DateCalendar calendar) =>
        StartOfMonth(year, month, UsesJulian(year, month, 1, calendar));

    internal static Int128 StartOfMonth(long monthIndex, DateCalendar calendar)
    {
        var (year, month) = FromMonthIndex(monthIndex);
        return StartOfMonth(year, month, calendar);
    }

    internal static ContinuousDateOnly ClampDay(Int128 day) => new((long)Int128.Clamp(day, long.MinValue, long.MaxValue));

    internal static ContinuousDateOnly PickDay(long year, int month, int preferredDay, DateCalendar calendar, bool forward)
    {
        if (calendar == DateCalendar.HistoricalGregorian && year == 1582 && month == 10 && preferredDay is >= 5 and <= 14)
        {
            preferredDay = forward ? 15 : 4;
        }
        bool julian = UsesJulian(year, month, preferredDay, calendar);
        int day = Math.Min(preferredDay, MonthLength(month, IsLeapYear(year, julian)));
        return ClampDay(StartOfMonth(year, month, julian) + day - 1);
    }

    internal static DayOfWeek Weekday(Int128 day) => (DayOfWeek)(int)((day % 7 + 8) % 7);

    private static Int128 StartOfMonth(long year, int month, bool julian)
    {
        Int128 precedingYears = (Int128)year - 1;
        Int128 start = 365 * precedingYears + FloorDivide(precedingYears, 4);
        start += julian ? _julianEpochDay : FloorDivide(precedingYears, 400) - FloorDivide(precedingYears, 100);
        bool leap = IsLeapYear(year, julian);
        for (int current = 1; current < month; current++) { start += MonthLength(current, leap); }
        return start;
    }

    private static bool UsesJulian(long year, int month, int day, DateCalendar calendar) =>
        calendar == DateCalendar.ProlepticJulian || (calendar == DateCalendar.HistoricalGregorian
        && (year < 1582 || (year == 1582 && (month < 10 || (month == 10 && day < 15)))));

    private static bool IsLeapYear(long year, bool julian) => year % 4 == 0 && (julian || year % 100 != 0 || year % 400 == 0);

    private static int MonthLength(int month, bool leap) => month switch
    {
        2 => leap ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    private static Int128 FloorDivide(Int128 value, int divisor) => value / divisor - (value % divisor < 0 ? 1 : 0);

    private static void ValidateCalendar(DateCalendar calendar)
    {
        if (calendar is < DateCalendar.ProlepticGregorian or > DateCalendar.HistoricalGregorian)
        {
            throw new ArgumentOutOfRangeException(nameof(calendar));
        }
    }

    private static Result<ContinuousDateOnly, DateConversionException> InvalidComponents() =>
        new(new DateConversionException(DateConversionFailure.InvalidComponents, "The civil date components are invalid."));
}
