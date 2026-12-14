namespace SoloUI.Controls;

/// <summary>The position type, scale and category order shared by the series in a Cartesian plot.</summary>
public sealed class ChartDomain
{
    private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);

    private ChartDomain(ChartDomainKind kind, ChartScale scale, ChartCategory[] categories)
    {
        Kind = kind;
        Scale = scale;
        for (int index = 0; index < categories.Length; index++)
        {
            var category = categories[index];
            ArgumentException.ThrowIfNullOrEmpty(category.Key);
            ArgumentNullException.ThrowIfNull(category.Label);
            if (!_positions.TryAdd(category.Key, index))
            {
                throw new ArgumentException("Category keys must be unique.", nameof(categories));
            }
        }
        Categories = Array.AsReadOnly(categories);
    }

    /// <summary>Creates a numerical domain with the requested scale.</summary>
    public static ChartDomain Numeric(ChartScale scale = ChartScale.Linear)
    {
        if (!Enum.IsDefined(scale)) { throw new ArgumentOutOfRangeException(nameof(scale)); }
        return new(ChartDomainKind.Numeric, scale, []);
    }

    /// <summary>Creates a calendar domain ordered by UTC instant.</summary>
    public static ChartDomain Calendar() => new(ChartDomainKind.Calendar, ChartScale.Linear, []);

    /// <summary>Copies category declarations and uses their order for positioning.</summary>
    public static ChartDomain OrderedCategories(IEnumerable<ChartCategory> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        return new(ChartDomainKind.Category, ChartScale.Linear, [.. categories]);
    }

    /// <summary>Gets the type of positions.</summary>
    public ChartDomainKind Kind { get; }
    /// <summary>Gets the scale of the domain.</summary>
    public ChartScale Scale { get; }
    /// <summary>Gets the declarations in display order. Empty for numerical and calendar domains.</summary>
    public IReadOnlyList<ChartCategory> Categories { get; }

    internal bool TryPosition(ChartCoordinate coordinate, out ChartPosition position)
    {
        position = default;
        if (coordinate.Kind != Kind) { return false; }
        switch (Kind)
        {
            case ChartDomainKind.Numeric:
                if (coordinate.Number is not { } value || !double.IsFinite(value)
                    || Scale == ChartScale.Logarithmic && value <= 0)
                {
                    return false;
                }
                position = new(value);
                return true;
            case ChartDomainKind.Calendar:
                if (coordinate.Instant is not { } instant) { return false; }
                position = new(0, instant.UtcTicks);
                return true;
            case ChartDomainKind.Category:
                if (coordinate.CategoryKey is not { } key || !_positions.TryGetValue(key, out int index)) { return false; }
                position = new(index);
                return true;
            default:
                return false;
        }
    }
}

internal readonly record struct ChartPosition(double Number, long Ticks = 0) : IComparable<ChartPosition>
{
    public int CompareTo(ChartPosition other) => Number != other.Number ? Number.CompareTo(other.Number) : Ticks.CompareTo(other.Ticks);
}
