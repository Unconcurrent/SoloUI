using OneFont.Fonts;

namespace OneFont.Shaping;

// A negative result rules out a match. Overlapping bit sets still go through the
// regular coverage search, including every contextual and positioning rule.
internal struct CoverageDigest
{
    private ulong _low;
    private ulong _middle;
    private ulong _high;

    internal readonly bool Contains(int glyph) =>
        (_low & (1UL << glyph)) != 0 && (_middle & (1UL << (glyph >> 5))) != 0 &&
        (_high & (1UL << (glyph >> 10))) != 0;

    internal readonly bool Intersects(in CoverageDigest other) =>
        (_low & other._low) != 0 && (_middle & other._middle) != 0 && (_high & other._high) != 0;

    internal void Add(int glyph)
    {
        _low |= 1UL << glyph;
        _middle |= 1UL << (glyph >> 5);
        _high |= 1UL << (glyph >> 10);
    }

    private static ulong Range(int start, int end)
    {
        int length = end - start + 1;
        if (length >= 64) { return ulong.MaxValue; }
        ulong bits = (1UL << length) - 1;
        return System.Numerics.BitOperations.RotateLeft(bits, start);
    }

    internal void Union(in CoverageDigest other)
    {
        _low |= other._low;
        _middle |= other._middle;
        _high |= other._high;
    }

    internal static CoverageDigest Read(ReadOnlySpan<byte> d, int sub, int type, bool positioning, ref int budget)
    {
        if (type == 0) { return default; }
        CoverageDigest any = new() { _low = ulong.MaxValue, _middle = ulong.MaxValue, _high = ulong.MaxValue };
        if (budget <= 0) { return any; }
        try
        {
            int field = sub + 2;
            int context = positioning ? 7 : 5;
            if ((type == context || type == context + 1) && Be.U16(d, sub) == 3)
            {
                // Format 3 lists input coverages explicitly. Chaining puts
                // backtrack coverage offsets ahead of the input count.
                field = type == context ? sub + 6 : sub + 6 + (2 * Be.U16(d, sub + 2));
            }
            int cov = OtCommon.Offset16(d, sub, field);
            if (cov == 0) { return any; }
            int fmt = Be.U16(d, cov);
            int count = Be.U16(d, cov + 2);
            budget -= count + 1;
            if (budget < 0 || fmt is not (1 or 2)) { return any; }
            CoverageDigest result = default;
            int pos = cov + 4;
            for (int i = 0; i < count; i++)
            {
                int start = Be.U16(d, pos);
                if (fmt == 1)
                {
                    result.Add(start);
                    pos += 2;
                }
                else
                {
                    int end = Be.U16(d, pos + 2);
                    if (end < start) { return any; }
                    result._low |= Range(start, end);
                    result._middle |= Range(start >> 5, end >> 5);
                    result._high |= Range(start >> 10, end >> 10);
                    pos += 6;
                }
            }
            return result;
        }
        catch (FontFormatException)
        {
            return any;
        }
    }
}
