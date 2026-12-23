using System.Runtime.CompilerServices;
using System.Text;
using OneFont;
using SoloUI.Platform;

namespace SoloUI.Text;

internal sealed class FontRegistry
{
    private readonly Func<string, IReadOnlyList<SystemFontFace>> _getFamilyFaces;
    private readonly Func<FontQuery, FontFallbackCandidates> _getFallbackFaces;
    private readonly IPlatformServices? _services;
    private readonly FontWorkingSet _workingSet = new();
    private readonly BundledFonts _bundled;
    private readonly List<(string Family, FontFace Face)> _privateFaces = [];
    private readonly FontFileCache _files;
    private readonly FontFileCoverage? _coverage;
    private readonly FontLookupCache<string, IReadOnlyList<SystemFontFace>> _families =
        new(128, 512 * 1024, StringComparer.OrdinalIgnoreCase);
    private readonly FontLookupCache<FontQuery, FontFallbackCandidates> _fallbacks = new(128, 1024 * 1024);
    private readonly FontLookupCache<Request, WeakReference<FontFace>?> _primary = new(256, 128 * 1024);
    private readonly FontLookupCache<DefaultRequest, FontFace?> _defaults = new(128, 16 * 1024);
    private readonly ConditionalWeakTable<FontFace, object> _rejected = new();
    private static readonly object _rejectedMarker = new();
    private Exception? _firstRejection;
    private ShapedRun? _coverageRun;

    internal FontRegistry(Func<string, IReadOnlyList<SystemFontFace>> getFamilyFaces,
        Func<FontQuery, IReadOnlyList<SystemFontFace>> getFallbackFaces, Func<string, byte[]> readFile,
        Func<string, byte[]>? readBundledFont = null)
        : this(query => new(getFallbackFaces(query).ToArray()), getFamilyFaces, readFile, readBundledFont)
    {
    }

    internal FontRegistry(IPlatformServices services, Func<string, byte[]> readFile)
        : this(services.GetFallbackFaces, services.GetFamilyFaces, readFile, readBundledFont: null, new FontFileCoverage())
        => _services = services;

    internal FontRegistry(Func<FontQuery, FontFallbackCandidates> getCandidates,
        Func<string, IReadOnlyList<SystemFontFace>> getFamilyFaces, Func<string, byte[]> readFile,
        Func<string, byte[]>? readBundledFont, FontFileCoverage? coverage = null)
    {
        _getFamilyFaces = getFamilyFaces;
        _getFallbackFaces = getCandidates;
        _bundled = new(readBundledFont, _workingSet);
        _files = new(readFile, _workingSet, coverage: coverage);
        _coverage = coverage;
    }

    internal void AddFont(string family, FontFace face, byte[] data)
    {
        _privateFaces.Add((family, face));
        _workingSet.Track(data);
        _workingSet.Track(face);
    }

    private FontFace? PrivateFace(Font request)
    {
        FontFace? best = null;
        int distance = int.MaxValue;
        foreach (var (family, face) in _privateFaces)
        {
            if (!string.Equals(family, request.Family, StringComparison.OrdinalIgnoreCase) || IsRejected(face)) continue;
            int score = Math.Abs(face.Weight - request.Weight) + (face.IsItalic == (request.Style == FontStyle.Italic) ? 0 : 1000);
            if (score >= distance) continue;
            best = face;
            distance = score;
        }
        return best;
    }

    internal long Generation { get; private set; }
    internal event Action? FaceRejected;
    internal long RetainedFileBytes => RetainedWorkingSet.SourceBytes;
    internal FontMemory RetainedWorkingSet
    {
        get
        {
            long catalogue = _bundled.CatalogueBytes + _files.CatalogueBytes + _families.RetainedBytes
                + _fallbacks.RetainedBytes + _primary.RetainedBytes + _defaults.RetainedBytes
                + (_coverage?.RetainedBytes ?? 0) + (_services?.RetainedFallbackBytes ?? 0);
            foreach (var entry in _privateFaces) { catalogue += 48 + 2L * entry.Family.Length; }
            foreach (var _ in _rejected) { catalogue += 48; }
            return _workingSet.Measure(catalogue);
        }
    }

    internal Result<ResourceUnavailableException> PrepareEssentialResources()
    {
        Font request = Theme.White.Font;
        while (DefaultFace(request) is { } face)
        {
            try
            {
                int glyph = face.GetGlyphIndex('A');
                if (glyph != 0 && face.Metrics.LineHeight > 0)
                {
                    _ = face.GetOutline(glyph);
                    return default;
                }
            }
            catch (FontFormatException error)
            {
                Reject(face, error);
                continue;
            }

            Reject(face, new InvalidDataException("A bundled font has no usable default text face."));
        }

        return new(EssentialUnavailable());
    }

    internal ResourceUnavailableException EssentialUnavailable()
        => ResourceUnavailableException.ForFrameworkResource("No usable default font is available.",
            _bundled.FirstFailure ?? _firstRejection);

    // Catalogue membership does not require loading a face or consulting its fallback.
    internal bool ContainsFamily(string family)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        foreach (var entry in _privateFaces)
        {
            if (string.Equals(entry.Family, family, StringComparison.OrdinalIgnoreCase)) return true;
        }
        foreach (BundledFace face in BundledFonts.Catalog)
        {
            if (string.Equals(face.Family, family, StringComparison.OrdinalIgnoreCase)) { return true; }
        }

        return GetFamilyFaces(family).Count != 0;
    }

    internal FontFace? Resolve(Font request) => ResolveFamily(request) ?? DefaultFace(request);

    internal FontFace? ResolveFamily(Font request)
    {
        Request key = new(request.Family, request.Weight, request.Style);
        if (_primary.TryGetValue(key, out var resolved))
        {
            if (resolved is null) { return null; }
            if (resolved.TryGetTarget(out FontFace? cached) && !IsRejected(cached)) { return cached; }
        }
        FontFace? face = PrivateFace(request) ?? _bundled.GetFace(request);
        if (face is not null && IsRejected(face))
        {
            _primary.Store(key, null, 128 + (2L * request.Family.Length));
            return null;
        }
        if (face is null)
        {
            IReadOnlyList<SystemFontFace> descriptors = GetFamilyFaces(request.Family);
            int best = int.MaxValue;
            for (int index = 0; index < descriptors.Count; index++)
            {
                SystemFontFace descriptor = descriptors[index];
                FontFace? candidate = _files.GetFace(descriptor);
                if (candidate is null || IsRejected(candidate)) { continue; }
                int score = Math.Abs(candidate.Weight - request.Weight)
                    + (candidate.IsItalic == (request.Style == FontStyle.Italic) ? 0 : 1000);
                if (score < best)
                {
                    best = score;
                    face = candidate;
                }
            }
        }

        _primary.Store(key, face is null ? null : new(face), 128 + (2L * request.Family.Length));
        return face;
    }

    private IReadOnlyList<SystemFontFace> GetFamilyFaces(string family)
    {
        if (!_families.TryGetValue(family, out IReadOnlyList<SystemFontFace>? descriptors))
        {
            descriptors = [.. _getFamilyFaces(family)];
            _families.Store(family, descriptors, DescriptorBytes(descriptors) + (2L * family.Length));
        }

        return descriptors;
    }

    internal FontFace? ResolveCluster(Font request, ReadOnlySpan<char> cluster, string? language = null)
    {
        FontFace? primary = Resolve(request);
        bool textPresentation = cluster.Length > 1 && cluster.Contains('\ufe0e');
        bool colorPresentation = !textPresentation && EmojiPresentation.WantsColor(cluster);
        if (colorPresentation && PreferredColorFace(request, primary, cluster) is { } color) { return color; }
        if (textPresentation && primary?.HasColorLayers == true) { primary = null; }
        if (Covers(primary, cluster)) { return primary; }

        FontFace? fallback = DefaultFace(request);
        if (Covers(fallback, cluster)) { return fallback; }
        if (!colorPresentation)
        {
            // Monochrome emoji can still use button artwork. Prefer an ordinary symbol outline for text.
            FontFace? symbols = _bundled.TryGetTextSymbols();
            if (Covers(symbols, cluster)) { return symbols; }
        }

        return ResolveFallbackCluster(request, primary, fallback, cluster, language, textPresentation);
    }

    private FontFace? PreferredColorFace(Font request, FontFace? primary, ReadOnlySpan<char> cluster)
    {
        if (primary?.HasColorLayers == true ||
            string.Equals(request.Family, "Noto Emoji", StringComparison.OrdinalIgnoreCase)) { return null; }
        FontFace? color = _bundled.TryGetColorEmoji();
        return color?.HasColorLayers == true && Covers(color, cluster) ? color : null;
    }

    private FontFace? ResolveFallbackCluster(Font request, FontFace? primary, FontFace? fallback,
        ReadOnlySpan<char> cluster, string? language, bool textPresentation)
    {
        int firstLength = cluster.Length > 1 && char.IsSurrogatePair(cluster[0], cluster[1]) ? 2 : Math.Min(cluster.Length, 1);
        ReadOnlySpan<char> initial = cluster[..firstLength];
        FontFace? partial = Covers(primary, initial) ? primary : null;
        partial ??= Covers(fallback, initial) ? fallback : null;
        FontFace? emoji = _bundled.TryGetEmoji();
        if (Covers(emoji, cluster)) { return emoji; }
        partial ??= Covers(emoji, initial) ? emoji : null;

        FontQuery query = new(request.Family, request.Weight, request.Style == FontStyle.Italic, language);
        foreach (SystemFontFace descriptor in GetFallbackFaces(query))
        {
            var metadata = ReadFallbackMetadata(descriptor);
            if (metadata.Rejected) { continue; }
            // A known miss can still contribute the first valid partial face for the initial scalar.
            if (metadata.Coverage is { } coverage && !MayCover(coverage, cluster)
                && (partial is not null || !MayCover(coverage, initial))) { continue; }
            FontFace? candidate = _files.GetFace(descriptor);
            if (candidate is null || IsRejected(candidate) || textPresentation && candidate.HasColorLayers) { continue; }
            if (Covers(candidate, cluster)) { return candidate; }
            partial ??= Covers(candidate, initial) ? candidate : null;
        }

        // Where the system offers no face, as in a browser, the bundled monospace face still has the mathematical,
        // box-drawing and block characters the proportional one leaves out.
        FontFace? monospace = _bundled.GetFace("JetBrains Mono", request.Weight, request.Style);
        if (Covers(monospace, cluster)) { return monospace; }
        if (partial is not null && !IsRejected(partial)) { return partial; }
        return primary is not null && !IsRejected(primary) ? primary : fallback;
    }

    private FontFileFace ReadFallbackMetadata(SystemFontFace descriptor) => descriptor.Coverage is { } coverage
        ? new(false, coverage)
        : _coverage?.GetFace(descriptor) ?? default;

    private FontFallbackCandidates GetFallbackFaces(FontQuery query)
    {
        if (!_fallbacks.TryGetValue(query, out var descriptors))
        {
            descriptors = _getFallbackFaces(query);
            _fallbacks.Store(query, descriptors,
                descriptors.RetainedBytes + (2L * (query.Family.Length + (query.Language?.Length ?? 0))));
        }
        return descriptors;
    }

    // A lazy outline or layout table can fail after its face header loaded successfully.
    internal void Reject(FontFace face, Exception? reason = null)
    {
        if (!IsRejected(face))
        {
            _rejected.Add(face, _rejectedMarker);
            _files.Reject(face);
            _firstRejection ??= reason;
            Generation++;
            FaceRejected?.Invoke();
        }
    }

    private FontFace? DefaultFace(Font request)
    {
        DefaultRequest key = new(request.Weight, request.Style);
        if (_defaults.TryGetValue(key, out FontFace? face) && (face is null || !IsRejected(face))) { return face; }
        ReadOnlySpan<BundledFace> catalog = BundledFonts.Catalog;
        ulong visited = 0;
        // The resource catalog is fixed and small; only a rejected choice makes this search advance to another face.
        for (int attempt = 0; attempt < catalog.Length; attempt++)
        {
            int best = int.MaxValue;
            int selected = -1;
            for (int index = 0; index < catalog.Length; index++)
            {
                if ((visited & (1UL << index)) != 0) { continue; }
                BundledFace candidate = catalog[index];
                if (candidate.Family is "Twemoji Mozilla" or BundledFonts.TextSymbolsFamily) { continue; }
                int family = candidate.Family switch { "Inter" => 0, "JetBrains Mono" => 10000, _ => 20000 };
                int score = family + Math.Abs(candidate.Weight - request.Weight) + (candidate.Style == request.Style ? 0 : 1000);
                if (score < best)
                {
                    best = score;
                    selected = index;
                }
            }

            if (selected < 0) { break; }
            visited |= 1UL << selected;
            BundledFace chosen = catalog[selected];
            face = _bundled.GetFace(chosen.Family, chosen.Weight, chosen.Style);
            if (face is null || IsRejected(face)) { continue; }
            _defaults.Store(key, face, 96);
            return face;
        }

        _defaults.Store(key, null, 96);
        return null;
    }

    private bool Covers(FontFace? face, ReadOnlySpan<char> cluster)
    {
        if (face is null || IsRejected(face)) { return false; }
        try
        {
            foreach (Rune rune in cluster.EnumerateRunes())
            {
                if (TextShaping.IsInvisible(rune.Value)) { continue; }
                int glyph = face.GetGlyphIndex(rune.Value);
                if (glyph == 0) { return false; }
                if (face.HasColorArtwork && !Rune.IsWhiteSpace(rune) && !HasInk(face, glyph))
                {
                    return HasShapedColorCoverage(face, cluster);
                }
            }
        }
        catch (FontFormatException error)
        {
            Reject(face, error);
            return false;
        }

        return true;
    }

    private static bool HasInk(FontFace face, int glyph) =>
        face.GetColorLayers(glyph).Count != 0 || !face.GetOutline(glyph).IsEmpty;

    private bool HasShapedColorCoverage(FontFace face, ReadOnlySpan<char> cluster)
    {
        if (!face.HasColorLayers || cluster.Length < 2) { return false; }
        var run = _coverageRun ??= new();
        try
        {
            TextShaping.ShapeRun(cluster, face, run);
            bool visible = false;
            for (int i = 0; i < run.GlyphCount; i++)
            {
                int scalar = run.Origins[i].CodePoint;
                if (TextShaping.IsInvisible(scalar) || Rune.IsWhiteSpace(new Rune(scalar))) { continue; }
                int glyph = run.Glyphs[i].GlyphId;
                if (glyph == 0 || !HasInk(face, glyph)) { return false; }
                visible = true;
            }
            return visible;
        }
        finally { run.Trim(); }
    }

    private bool IsRejected(FontFace face) => _rejected.TryGetValue(face, out _);

    private static bool MayCover(FontCoverage coverage, ReadOnlySpan<char> cluster)
    {
        foreach (Rune rune in cluster.EnumerateRunes())
        {
            if (!TextShaping.IsInvisible(rune.Value) && !coverage.MayContain(rune.Value)) { return false; }
        }
        return true;
    }

    private static long DescriptorBytes(IReadOnlyList<SystemFontFace> faces)
    {
        long bytes = 96;
        for (int index = 0; index < faces.Count; index++)
        {
            var face = faces[index];
            // The provider budgets the shared coverage table. A cached list retains its descriptor and reference.
            bytes += FontFallbackCandidates.DescriptorBytes(face);
        }
        return bytes;
    }

    private readonly record struct Request(string Family, int Weight, FontStyle Style);
    private readonly record struct DefaultRequest(int Weight, FontStyle Style);
}
