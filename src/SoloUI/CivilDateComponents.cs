namespace SoloUI;

/// <summary>The era of a civil date.</summary>
public enum DateEra
{
    /// <summary>AD 1 and later.</summary>
    AnnoDomini,

    /// <summary>1 BC and earlier.</summary>
    BeforeChrist,
}

/// <summary>The calendar used to interpret or label an absolute day.</summary>
public enum DateCalendar
{
    /// <summary>Gregorian leap rules throughout the calendar.</summary>
    ProlepticGregorian,

    /// <summary>Julian leap rules throughout the calendar.</summary>
    ProlepticJulian,

    /// <summary>Julian through October 4, 1582 and Gregorian from October 15, 1582.</summary>
    HistoricalGregorian,
}

/// <summary>A civil date label whose meaning is determined by the selected calendar.</summary>
/// <param name="Era">The era.</param>
/// <param name="Year">The positive year within the era. There is no civil year zero.</param>
/// <param name="Month">The month, from 1 through 12.</param>
/// <param name="Day">The day of the month, starting at 1.</param>
public readonly record struct CivilDateComponents(DateEra Era, long Year, int Month, int Day);
