using System.Globalization;

namespace SoloUI.Controls;

internal readonly record struct ChartAxis(
    ChartDomainKind Kind, ChartScale Scale, ChartPosition Minimum, ChartPosition Maximum, bool Reversed)
{
    private const double _finiteOutside = 1e12;

    internal static ChartAxis Create(ChartDomain domain, ChartAxisOptions options, ChartPosition minimum, ChartPosition maximum)
    {
        if (options.Range is { } range)
        {
            _ = domain.TryPosition(range.Minimum, out minimum);
            _ = domain.TryPosition(range.Maximum, out maximum);
        }
        else if (domain.Kind == ChartDomainKind.Category)
        {
            minimum = new(0);
            maximum = new(Math.Max(0, domain.Categories.Count - 1));
        }
        return Create(domain.Kind, domain.Scale, options, minimum, maximum);
    }

    internal static ChartAxis Create(ChartDomainKind kind, ChartScale scale, ChartAxisOptions options,
        ChartPosition minimum, ChartPosition maximum)
    {
        if (kind == ChartDomainKind.Category)
        {
            return new(kind, scale, new(minimum.Number - 0.5), new(maximum.Number + 0.5), options.Reversed);
        }
        if (options.Range.HasValue) { return new(kind, scale, minimum, maximum, options.Reversed); }
        if (kind == ChartDomainKind.Calendar)
        {
            long span = maximum.Ticks - minimum.Ticks;
            long pad = span == 0 ? TimeSpan.TicksPerHour : Math.Max(1, span / 20);
            return new(kind, scale, new(0, Math.Max(0, minimum.Ticks - pad)),
                new(0, Math.Min(DateTime.MaxValue.Ticks, maximum.Ticks + pad)), options.Reversed);
        }
        return WithNumericPadding(scale, minimum.Number, maximum.Number, options.Reversed);
    }

    private static ChartAxis WithNumericPadding(ChartScale scale, double minimum, double maximum, bool reversed)
    {
        if (scale == ChartScale.Logarithmic)
        {
            double margin = minimum == maximum ? 2 : Math.Pow(10, (Math.Log10(maximum) - Math.Log10(minimum)) / 20);
            return new(ChartDomainKind.Numeric, scale, new(Math.Max(double.Epsilon, minimum / margin)),
                new(Math.Min(double.MaxValue, maximum * margin)), reversed);
        }

        double padding = minimum == maximum ? Math.Max(1, Math.Abs(minimum) / 20) : (maximum / 20) - (minimum / 20);
        double lower = Math.Max(-double.MaxValue, minimum - padding);
        double upper = Math.Min(double.MaxValue, maximum + padding);
        return new(ChartDomainKind.Numeric, scale, new(lower), new(upper), reversed);
    }

    internal double Normalize(ChartPosition value)
    {
        if (Kind == ChartDomainKind.Calendar)
        {
            return (value.Ticks - Minimum.Ticks) / (double)(Maximum.Ticks - Minimum.Ticks);
        }
        if (Scale == ChartScale.Logarithmic)
        {
            double span = LogRatio(Maximum.Number, Minimum.Number);
            return Math.Clamp(LogRatio(value.Number, Minimum.Number) / span, -_finiteOutside, _finiteOutside);
        }
        return Math.Clamp(Ratio(value.Number, Minimum.Number, Maximum.Number), -_finiteOutside, _finiteOutside);
    }

    internal ChartPosition At(double fraction)
    {
        if (Kind == ChartDomainKind.Calendar)
        {
            return new(0, Minimum.Ticks + (long)Math.Round((Maximum.Ticks - Minimum.Ticks) * (decimal)fraction));
        }
        if (Scale == ChartScale.Logarithmic)
        {
            if (fraction <= 0) { return Minimum; }
            if (fraction >= 1) { return Maximum; }
            double span = LogRatio(Maximum.Number, Minimum.Number);
            double logarithm = Math.Log(Minimum.Number) + span * fraction;
            return new(Math.Clamp(Math.Exp(logarithm), Minimum.Number, Maximum.Number));
        }
        return new((Minimum.Number * (1 - fraction)) + (Maximum.Number * fraction));
    }

    internal string Format(ChartPosition position, ChartDomain domain, ChartAxisOptions options, CultureInfo? culture, TimeZoneInfo zone)
    {
        return Kind switch
        {
            ChartDomainKind.Calendar => SoloFormat.Timestamp(
                TimeZoneInfo.ConvertTime(new DateTimeOffset(position.Ticks, TimeSpan.Zero), zone), options.Format, culture),
            ChartDomainKind.Category => domain.Categories[(int)position.Number].Label,
            _ => SoloFormat.Real(position.Number, options.Format ?? "G4", culture),
        };
    }

    private static double Ratio(double value, double minimum, double maximum)
    {
        double span = maximum - minimum;
        return double.IsFinite(span) ? (value - minimum) / span
            : ((value / 2) - (minimum / 2)) / ((maximum / 2) - (minimum / 2));
    }

    private static double LogRatio(double value, double origin)
    {
        double relative = (value - origin) / origin;
        return Math.Abs(relative) < 0.5 ? double.LogP1(relative) : Math.Log(value) - Math.Log(origin);
    }
}

internal readonly record struct ChartViewport(double DomainStart, double DomainEnd, double ValueStart, double ValueEnd)
{
    internal static ChartViewport Full => new(0, 1, 0, 1);
}
