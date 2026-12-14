namespace SoloUI;

/// <summary>Describes why a civil day or timestamp conversion failed.</summary>
public enum DateConversionFailure
{
    /// <summary>The date fields do not form a valid civil label.</summary>
    InvalidComponents,

    /// <summary>The date label is in the historical October 1582 gap.</summary>
    HistoricalGap,

    /// <summary>The day is outside the destination's representable date range.</summary>
    DateOutOfRange,

    /// <summary>The supplied timestamp kind is undefined.</summary>
    InvalidKind,

    /// <summary>The supplied offset is outside the permitted range or has sub-minute precision.</summary>
    InvalidOffset,

    /// <summary>The resulting UTC instant is outside the timestamp range.</summary>
    InstantOutOfRange,
}

/// <summary>The typed failure returned from a civil day or timestamp conversion.</summary>
public sealed class DateConversionException : Exception
{
    internal DateConversionException(DateConversionFailure failure, string message) : base(message) => Failure = failure;

    /// <summary>Gets the reason for the failed conversion.</summary>
    public DateConversionFailure Failure { get; }
}
