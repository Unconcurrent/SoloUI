namespace OneFont.Shaping;

/// <summary>
/// Working storage one thread reuses from run to run so shaping allocates nothing per run once it has warmed up: the glyph list a run is
/// shaped into, the lookup engines and the sort space for cluster order. Each thread has its own, so concurrent callers never share it;
/// a call uses it from start to finish and does not call out, so it is never entered twice.
/// </summary>
internal sealed class ShapeScratch
{
    // What an idle thread keeps; a longer run grows the space for that call only.
    private const int _retainedGlyphs = 1 << 14;

    [ThreadStatic]
    private static ShapeScratch? _current;

    /// <summary>The shaped glyphs of the stretch being shaped, in logical order.</summary>
    public readonly List<ShapedRunGlyph> Run = [];

    /// <summary>The result the 1.0 list API builds its clusters from.</summary>
    public readonly ShapedRun Temp = new();

    public ShapeContext? Context;
    public Engine? GsubEngine;
    public Engine? GposEngine;

    // The decomposed characters a syllable shaper (Indic, Universal Shaping Engine) classifies before it builds glyph records.
    public int[] RunCodePoints = [];
    public int[] RunClusters = [];
    public byte[] RunCategories = [];
    public byte[] RunMatras = [];
    public bool[] RunAbove = [];

    // Input, selector filtering and syllable decomposition are simultaneously live during shaping.
    public int[] InputCodePoints = [];
    public int[] InputClusters = [];
    public byte[] GraphemeStarts = [];
    public int[] FilteredCodePoints = [];
    public int[] FilteredClusters = [];
    public int[] SanitizedCodePoints = [];

    // One paragraph's levels, resolved before its runs are shaped.
    public int[] BidiCodePoints = [];
    public int[] BidiOffsets = [];
    public byte[] BidiLevels = [];

    private long[] _travel = [];
    public long[] SortKeys = [];
    public ShapedClusterRange[] SortItems = [];
    public ShapedGlyph[] GlyphCopy = [];
    public ShapedGlyphOrigin[] OriginCopy = [];

    public static ShapeScratch Current => _current ??= new ShapeScratch();

    /// <summary>Lets go of anything a long run made large.</summary>
    public void Trim()
    {
        if (Run.Capacity > _retainedGlyphs)
        {
            Run.Clear();
            Run.Capacity = 0;
        }

        if (SortKeys.Length > _retainedGlyphs)
        {
            SortKeys = [];
            SortItems = [];
        }

        if (RunCodePoints.Length > _retainedGlyphs)
        {
            RunCodePoints = [];
            RunClusters = [];
            RunCategories = [];
            RunMatras = [];
            RunAbove = [];
        }

        if (GlyphCopy.Length > _retainedGlyphs)
        {
            GlyphCopy = [];
            OriginCopy = [];
        }

        if (InputCodePoints.Length > _retainedGlyphs)
        {
            InputCodePoints = [];
            InputClusters = [];
            GraphemeStarts = [];
        }

        if (FilteredCodePoints.Length > _retainedGlyphs)
        {
            FilteredCodePoints = [];
            FilteredClusters = [];
        }

        if (SanitizedCodePoints.Length > _retainedGlyphs) { SanitizedCodePoints = []; }
        if (_travel.Length > _retainedGlyphs) { _travel = []; }
        if (BidiCodePoints.Length > _retainedGlyphs)
        {
            BidiCodePoints = [];
            BidiOffsets = [];
            BidiLevels = [];
        }

        Temp.Trim();
    }

    /// <summary>Space for the pen travel up to each glyph. The shared pool would drop it under memory pressure and allocate again.</summary>
    public long[] TravelFor(int size)
    {
        if (_travel.Length < size) { _travel = new long[Math.Max(size, 64)]; }
        return _travel;
    }

    public void EnsureBidi(int size)
    {
        if (BidiCodePoints.Length >= size) { return; }
        int n = Math.Max(size, 64);
        BidiCodePoints = new int[n];
        BidiOffsets = new int[n];
        BidiLevels = new byte[n];
    }

    /// <summary>Makes the syllable shapers' character arrays at least <paramref name="size"/> long, keeping what they hold.</summary>
    public void EnsureRun(int size)
    {
        if (RunCodePoints.Length < size)
        {
            int n = Math.Max(size, 64);
            Array.Resize(ref RunCodePoints, n);
            Array.Resize(ref RunClusters, n);
            Array.Resize(ref RunCategories, n);
            Array.Resize(ref RunMatras, n);
            Array.Resize(ref RunAbove, n);
        }
    }

    public void EnsureInput(int size)
    {
        if (InputCodePoints.Length >= size) { return; }
        int capacity = Math.Max(size, 64);
        Array.Resize(ref InputCodePoints, capacity);
        Array.Resize(ref InputClusters, capacity);
        Array.Resize(ref GraphemeStarts, checked(capacity + 1));
    }

    public void EnsureFiltered(int size)
    {
        if (FilteredCodePoints.Length >= size) { return; }
        int capacity = Math.Max(size, 64);
        Array.Resize(ref FilteredCodePoints, capacity);
        Array.Resize(ref FilteredClusters, capacity);
    }

    public void EnsureSanitized(int size)
    {
        if (SanitizedCodePoints.Length < size)
        {
            Array.Resize(ref SanitizedCodePoints, Math.Max(size, 64));
        }
    }

    public Engine GetEngine(bool gpos, LayoutTable table, Gdef? gdef, GlyphBuffer buffer, int numGlyphs, int textLength, bool rtl)
    {
        Engine? e = gpos ? GposEngine : GsubEngine;
        if (e is null)
        {
            e = new Engine(table, gdef, buffer, numGlyphs, textLength, rtl);
            if (gpos)
            {
                GposEngine = e;
            }
            else
            {
                GsubEngine = e;
            }
        }
        else
        {
            e.Reset(table, gdef, buffer, numGlyphs, textLength, rtl);
        }

        return e;
    }
}

