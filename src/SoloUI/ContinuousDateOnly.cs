namespace SoloUI;

/// <summary>An absolute civil day counted from proleptic Gregorian January 1, AD 1.</summary>
/// <param name="DayNumber">The signed day count. Zero is the epoch and one is the next day.</param>
public readonly record struct ContinuousDateOnly(long DayNumber) : IComparable<ContinuousDateOnly>
{
    /// <summary>Gets the first representable day.</summary>
    public static ContinuousDateOnly MinValue => new(long.MinValue);

    /// <summary>Gets the last representable day.</summary>
    public static ContinuousDateOnly MaxValue => new(long.MaxValue);

    /// <summary>Gets the weekday, continuing through the historical cutover and era boundary.</summary>
    public DayOfWeek DayOfWeek => (DayOfWeek)((DayNumber % 7 + 8) % 7);

    /// <summary>Preserves the Gregorian day represented by a framework date.</summary>
    public static ContinuousDateOnly FromDateOnly(DateOnly date) => new(date.DayNumber);

    /// <summary>Takes the Gregorian date fields of a timestamp without converting its time zone.</summary>
    public static ContinuousDateOnly FromDateTime(DateTime dateTime) => FromDateOnly(DateOnly.FromDateTime(dateTime));

    /// <summary>Takes the Gregorian date fields in the timestamp's stored offset.</summary>
    public static ContinuousDateOnly FromDateTimeOffset(DateTimeOffset dateTimeOffset) => FromDateTime(dateTimeOffset.DateTime);

    /// <summary>Returns the same Gregorian day or a date range failure.</summary>
    public Result<DateOnly, DateConversionException> ToDateOnly() => IsFrameworkDay
        ? new(DateOnly.FromDayNumber((int)DayNumber))
        : new(DateOutsideFramework());

    /// <summary>Combines the same Gregorian day with the supplied wall time and kind without a zone conversion.</summary>
    public Result<DateTime, DateConversionException> ToDateTime(TimeOnly time, DateTimeKind kind)
    {
        if (!IsFrameworkDay) { return new(DateOutsideFramework()); }
        if (kind is not (DateTimeKind.Unspecified or DateTimeKind.Utc or DateTimeKind.Local))
        {
            return new(new DateConversionException(DateConversionFailure.InvalidKind, "The timestamp kind is invalid."));
        }
        return new(new DateTime(FrameworkTicks(time), kind));
    }

    /// <summary>Combines the same Gregorian day with the supplied wall time and offset.</summary>
    /// <remarks>The resulting UTC instant must also fit the framework timestamp range.</remarks>
    public Result<DateTimeOffset, DateConversionException> ToDateTimeOffset(TimeOnly time, TimeSpan offset)
    {
        if (!IsFrameworkDay) { return new(DateOutsideFramework()); }
        if (offset < TimeSpan.FromHours(-14) || offset > TimeSpan.FromHours(14) || offset.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            return new(new DateConversionException(DateConversionFailure.InvalidOffset,
                "The offset must be a whole number of minutes within 14 hours of UTC."));
        }
        long ticks = FrameworkTicks(time);
        long utcTicks = ticks - offset.Ticks;
        if (utcTicks < 0 || utcTicks > DateTime.MaxValue.Ticks)
        {
            return new(new DateConversionException(DateConversionFailure.InstantOutOfRange,
                "The UTC instant is outside the framework timestamp range."));
        }
        return new(new DateTimeOffset(ticks, offset));
    }

    /// <summary>Interprets civil components in the supplied calendar.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The calendar enumeration value is undefined.</exception>
    public static Result<ContinuousDateOnly, DateConversionException> FromComponents(
        CivilDateComponents components, DateCalendar calendar) => CivilDateMath.FromComponents(components, calendar);

    /// <summary>Returns the supplied calendar's label for this absolute day.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The calendar enumeration value is undefined.</exception>
    public CivilDateComponents GetComponents(DateCalendar calendar) => CivilDateMath.GetComponents(DayNumber, calendar);

    /// <summary>Formats this day using the short date pattern and the selected civil calendar.</summary>
    public string ToShortDateString(DateCalendar calendar = DateCalendar.HistoricalGregorian,
        System.Globalization.CultureInfo? culture = null) =>
        CivilDateFormat.For(culture ?? System.Globalization.CultureInfo.CurrentCulture).Format(GetComponents(calendar));

    /// <inheritdoc/>
    public int CompareTo(ContinuousDateOnly other) => DayNumber.CompareTo(other.DayNumber);

    /// <summary>Checks whether the first day precedes the second.</summary>
    public static bool operator <(ContinuousDateOnly left, ContinuousDateOnly right) => left.DayNumber < right.DayNumber;

    /// <summary>Checks whether the first day follows the second.</summary>
    public static bool operator >(ContinuousDateOnly left, ContinuousDateOnly right) => left.DayNumber > right.DayNumber;

    /// <summary>Checks whether the first day precedes or equals the second.</summary>
    public static bool operator <=(ContinuousDateOnly left, ContinuousDateOnly right) => left.DayNumber <= right.DayNumber;

    /// <summary>Checks whether the first day follows or equals the second.</summary>
    public static bool operator >=(ContinuousDateOnly left, ContinuousDateOnly right) => left.DayNumber >= right.DayNumber;

    private bool IsFrameworkDay => DayNumber >= 0 && DayNumber <= DateOnly.MaxValue.DayNumber;

    private long FrameworkTicks(TimeOnly time) => DayNumber * TimeSpan.TicksPerDay + time.Ticks;

    private static DateConversionException DateOutsideFramework() =>
        new(DateConversionFailure.DateOutOfRange, "The day is outside the framework date range.");
}
