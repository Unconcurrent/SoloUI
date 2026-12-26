namespace SoloUI;

/// <summary>
/// The one pixel-edge rounding rule of section 12 for layout, canvas, clips and pointer mapping, and the only place it is
/// written: an edge rounds to the nearest physical pixel edge with ties toward positive infinity, the floor of the value
/// plus one half.
/// </summary>
/// <remarks>
/// Unlike ties away from zero, the floor of x plus one half is unchanged by adding a whole-pixel origin, negative values
/// included. The final clamp to the int range does not commute with that shift, so mappings add the origin first and round
/// the absolute value once.
/// </remarks>
internal static class LayoutRounding
{
    /// <summary>Rounds a coordinate already in physical pixels to its pixel edge.</summary>
    public static int RoundPhysical(double physical) => (int)Math.Clamp(NearestPhysical(physical), int.MinValue, int.MaxValue);

    /// <summary>
    /// Returns the nearest physical pixel position of <paramref name="physical"/>, ties toward positive infinity, the one
    /// rounding rule (section 12), without limiting it to the int range, so geometry far outside a surface, such as the
    /// centre of a very wide stroke, keeps its true position until it is clipped.
    /// </summary>
    public static double NearestPhysical(double physical) =>
        Math.Abs(physical) >= 4_503_599_627_370_496d ? physical : Math.Floor(physical + 0.5);

    internal static long ScrolledEdge(float position, float extent, float scale, Int128 origin)
    {
        if (origin >= int.MinValue && origin <= int.MaxValue)
        {
            double physical = ((double)position + extent) * scale;
            if (physical is >= int.MinValue and <= int.MaxValue)
            {
                return (long)origin + (long)NearestPhysical(physical);
            }
        }

        var (edge, residue) = ScaledSum(position, extent, scale);
        // At these extremes no signed 64-bit scrolling origin can bring the edge back into range.
        const double limit = 36_893_488_147_419_103_232d;
        if (edge >= limit) { return long.MaxValue; }
        if (edge <= -limit) { return long.MinValue; }
        var whole = (Int128)edge;
        var fraction = (edge - (double)whole) + residue;
        return (long)Int128.Clamp(origin + whole + (Int128)NearestPhysical(fraction), long.MinValue, long.MaxValue);
    }

    internal static double TranslatedEdge(float position, double extent, float scale, long origin, float offset = 0)
    {
        if (origin is >= int.MinValue and <= int.MaxValue) { return ((position + extent + offset) * scale) + origin; }
        var (edge, residue) = ScaledSum(position, extent, scale);
        if (offset != 0)
        {
            var (shifted, shiftResidue) = SumWithResidue(edge, (double)offset * scale);
            edge = shifted;
            residue += shiftResidue;
        }
        return AddPhysical(edge, origin) + residue;
    }

    // Keep small extents until the large coordinate and its scrolling translation have cancelled.
    private static (double Edge, double Residue) ScaledSum(float position, double extent, float scale) =>
        SumWithResidue((double)position * scale, extent * scale);

    private static (double Sum, double Residue) SumWithResidue(double first, double second)
    {
        double sum = first + second;
        double roundedSecond = sum - first;
        return (sum, (first - (sum - roundedSecond)) + (second - roundedSecond));
    }

    internal static double AddPhysical(double coordinate, long origin)
    {
        if (origin is >= -9_007_199_254_740_992L and <= 9_007_199_254_740_992L) { return coordinate + origin; }
        double projected = origin;
        return (coordinate + projected) + (double)((Int128)origin - (Int128)projected);
    }

    internal static double SubtractPhysical(double coordinate, long origin)
    {
        if (origin is >= -9_007_199_254_740_992L and <= 9_007_199_254_740_992L) { return coordinate - origin; }
        double projected = origin;
        return (coordinate - projected) - (double)((Int128)origin - (Int128)projected);
    }

    /// <summary>Returns the physical pixel edge of the logical coordinate <paramref name="logical"/> at <paramref name="scale"/>.</summary>
    public static int PhysicalEdge(double logical, float scale) => RoundPhysical(logical * scale);

    // A pointer at a subpixel coordinate belongs to the device pixel containing it.
    internal static int ContainingPixel(float coordinate, float scale) => (int)MathF.Floor(coordinate * scale);

    /// <summary>Returns the logical coordinate of a physical pixel edge.</summary>
    /// <remarks>
    /// Divided in double precision and rounded to float once, so the result never decreases as the edge grows, even past
    /// the 2 to the 24 pixels a float holds exactly.
    /// </remarks>
    public static float LogicalEdge(int physical, float scale) => (float)(physical / (double)scale);

    // Whole pixels that fit in a bounded offer. Division back to logical units may round either way.
    public static float FloorSize(float logical, float scale)
    {
        if (!float.IsFinite(logical) || logical <= 0) { return logical; }
        var pixels = Math.Floor((double)logical * scale);
        if (pixels > int.MaxValue) { return logical; }

        int count = (int)pixels;
        while (count > 0 && LogicalEdge(count, scale) > logical) { count--; }
        while (count < int.MaxValue && LogicalEdge(count + 1, scale) <= logical) { count++; }
        return LogicalEdge(count, scale);
    }

    /// <summary>Rounds a size up to whole physical pixels, so content measured at it is never cut.</summary>
    /// <remarks>
    /// The result is the logical size of the fewest whole pixels whose logical size, computed as <see cref="LogicalEdge"/>
    /// computes it, is at least <paramref name="logical"/>. No tolerance is involved: any positive excess gets its pixel,
    /// and a size that came from a pixel edge maps back to exactly that edge at every scale. A size beyond the largest int
    /// pixel count, which no pixel grid can cover, is returned unchanged, as an unbounded size is, so it is never cut.
    /// </remarks>
    public static float CeilingSize(float logical, float scale)
    {
        if (!float.IsFinite(logical) || logical <= 0)
        {
            return logical;
        }

        var pixels = Math.Ceiling((double)logical * scale);
        if (pixels > int.MaxValue)
        {
            return logical;
        }

        // The double ceiling is only a first guess once float rounding is involved, so it moves up until the edge covers the
        // size and then down while one pixel fewer still covers it; LogicalEdge never decreases, so both moves are exact.
        while (LogicalEdge((int)pixels, scale) < logical)
        {
            if (pixels == int.MaxValue)
            {
                return logical;
            }

            pixels++;
        }

        while (pixels > 0 && LogicalEdge((int)(pixels - 1), scale) >= logical)
        {
            pixels--;
        }

        return LogicalEdge((int)pixels, scale);
    }
}
