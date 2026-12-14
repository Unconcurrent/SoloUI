using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

// Cold font discovery. The text engine owns coverage, full face loading,
// glyph selection, shaping, and weight/style selection.
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxFontDiscovery : IDisposable
{
    private readonly nint _config;
    private readonly string _sysRoot;
    private readonly LinuxFontFallbackCache _fallbacks;
    private bool _disposed;

    private LinuxFontDiscovery(nint config, string sysRoot)
    {
        _config = config;
        _sysRoot = sysRoot;
        _fallbacks = new(OpenFallbackFaces);
    }

    internal static Result<LinuxFontDiscovery, PlatformException> Create()
    {
        nint config = 0;
        bool transferred = false;
        try
        {
            config = FontconfigNative.LoadConfig();
            if (config == 0)
            {
                return new(new PlatformException("The system font configuration could not be loaded."));
            }

            string sysRoot = Marshal.PtrToStringUTF8(FontconfigNative.GetSysRoot(config)) ?? string.Empty;
            var discovery = new LinuxFontDiscovery(config, sysRoot);
            transferred = true;
            return new(discovery);
        }
        catch (DllNotFoundException error)
        {
            return new(new PlatformException("System font discovery is unavailable.", error));
        }
        catch (EntryPointNotFoundException error)
        {
            return new(new PlatformException("The system font configuration API is unavailable.", error));
        }
        finally
        {
            if (!transferred && config != 0)
            {
                FontconfigNative.DestroyConfig(config);
            }
        }
    }

    internal long RetainedFallbackBytes => _fallbacks.RetainedBytes;

    internal IReadOnlyList<string> FamilyNames() => FontconfigFamilyQuery.Names(_config);

    internal FontFallbackCandidates GetFallbackFaces(FontQuery query)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateQuery(query);
        return _fallbacks.Candidates(query);
    }

    private SortedFontFaces? OpenFallbackFaces(FontQuery query)
    {
        nint pattern = FontconfigNative.CreatePattern();
        if (pattern == 0) { return null; }

        nint set = 0;
        bool transferred = false;
        try
        {
            if (!FillRequest(pattern, query) || FontconfigNative.Substitute(_config, pattern, 0) == 0)
            {
                return null;
            }

            FontconfigNative.SubstituteDefaults(pattern);
            // Preserve Fontconfig ordering and every candidate. The resolver validates full grapheme coverage.
            set = FontconfigNative.Sort(_config, pattern, 0, 0, out int result);
            if (set == 0 || result != 0 || ((FontconfigSet*)set)->Count == 0) { return null; }

            var sorted = new SortedFontFaces(this, pattern, set);
            transferred = true;
            return sorted;
        }
        finally
        {
            if (!transferred)
            {
                if (set != 0) { FontconfigNative.DestroySet(set); }
                FontconfigNative.DestroyPattern(pattern);
            }
        }
    }

    // Literal installed family only, including alternate/localized catalog names;
    // aliases and fallback substitutions do not establish family presence.
    internal Result<IReadOnlyList<SystemFontFace>, PlatformException> GetFamilyFaces(string family)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(family);
        if (string.IsNullOrWhiteSpace(family))
        {
            return new(Array.Empty<SystemFontFace>());
        }

        var listed = FontconfigFamilyQuery.List(_config, family);
        if (!listed.IsSuccess)
        {
            return new(listed.Error);
        }

        nint fonts = listed.Value;
        try
        {
            return new(CopyExactFamily((FontconfigSet*)fonts, family));
        }
        finally
        {
            FontconfigNative.DestroySet(fonts);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _fallbacks.Dispose();
            FontconfigNative.DestroyConfig(_config);
        }
    }

    private ReadOnlyCollection<SystemFontFace> CopyExactFamily(FontconfigSet* fonts, string family)
    {
        var faces = new List<SystemFontFace>(fonts->Count);
        var seen = new HashSet<SystemFontFace>();
        for (int index = 0; index < fonts->Count; index++)
        {
            nint font = fonts->Fonts[index];
            if (FontconfigFamilyQuery.Matches(font, family) && TryCopyFace(font, out var face) && seen.Add(face))
            {
                faces.Add(face);
            }
        }

        return faces.AsReadOnly();
    }

    private sealed class SortedFontFaces(LinuxFontDiscovery owner, nint pattern, nint set) : ISortedFontFaces
    {
        private FontconfigSet* Fonts => (FontconfigSet*)set;

        // Fontconfig owns the referenced font patterns. The sort allocates its own pointer array.
        public long RetainedBytes => 96 + ((long)Fonts->Count * IntPtr.Size);
        public int Position { get; set; }

        public bool TryReadNext(out SystemFontFace face)
        {
            while (Position < Fonts->Count)
            {
                nint prepared = FontconfigNative.PrepareFace(owner._config, pattern, Fonts->Fonts[Position++]);
                if (prepared == 0) { break; }
                try
                {
                    if (owner.TryCopyFace(prepared, out face)) { return true; }
                }
                finally
                {
                    FontconfigNative.DestroyPattern(prepared);
                }
            }

            face = default;
            return false;
        }

        public void Dispose()
        {
            FontconfigNative.DestroySet(set);
            FontconfigNative.DestroyPattern(pattern);
        }
    }

    private bool TryCopyFace(nint font, out SystemFontFace face)
    {
        face = default;
        int outline;
        fixed (byte* property = "outline\0"u8)
        {
            if (FontconfigNative.GetBoolean(font, property, 0, out outline) != 0 || outline == 0)
            {
                return false;
            }
        }

        string? format = ReadString(font, "fontformat\0"u8);
        if (!string.Equals(format, "TrueType", StringComparison.Ordinal) && !string.Equals(format, "CFF", StringComparison.Ordinal))
        {
            return false;
        }

        string? file = ReadString(font, "file\0"u8);
        if (string.IsNullOrEmpty(file))
        {
            return false;
        }

        int packedIndex;
        fixed (byte* property = "index\0"u8)
        {
            if (FontconfigNative.GetInteger(font, property, 0, out packedIndex) != 0)
            {
                return false;
            }
        }

        // Fontconfig uses the upper bits for FreeType named variable instances.
        // A managed font loader needs only the collection ordinal in the file;
        // the text engine applies its requested weight/style to that face.
        string path = Path.GetFullPath(_sysRoot.Length == 0 ? file : Path.Join(_sysRoot, file));
        face = new SystemFontFace(path, packedIndex & 0xffff);
        return true;
    }

    private static string? ReadString(nint pattern, ReadOnlySpan<byte> name)
    {
        fixed (byte* property = name)
        {
            return FontconfigNative.GetString(pattern, property, 0, out nint value) == 0
                ? Marshal.PtrToStringUTF8(value) : null;
        }
    }

    private static void ValidateQuery(in FontQuery query)
    {
        ArgumentException.ThrowIfNullOrEmpty(query.Family);
        if (query.Family.Contains('\0', StringComparison.Ordinal)
            || query.Language?.Contains('\0', StringComparison.Ordinal) == true)
        {
            throw new ArgumentException("Font family and language cannot contain NUL characters.", nameof(query));
        }

        if (query.Weight is < 100 or > 900)
        {
            throw new ArgumentOutOfRangeException(nameof(query), "Font weight must be between 100 and 900.");
        }
    }

    private static bool FillRequest(nint pattern, in FontQuery query)
    {
        if (!AddText(pattern, "family\0"u8, query.Family)
            || !AddNumber(pattern, "weight\0"u8, FontconfigNative.GetWeight(query.Weight))
            || !AddNumber(pattern, "slant\0"u8, query.Italic ? 100 : 0))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(query.Language) && !AddText(pattern, "lang\0"u8, query.Language))
        {
            return false;
        }

        fixed (byte* property = "outline\0"u8)
        {
            return FontconfigNative.AddBoolean(pattern, property, 1) != 0;
        }
    }

    private static bool AddText(nint pattern, ReadOnlySpan<byte> name, string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value + '\0');
        fixed (byte* property = name)
        fixed (byte* text = utf8)
        {
            return FontconfigNative.AddString(pattern, property, text) != 0;
        }
    }

    private static bool AddNumber(nint pattern, ReadOnlySpan<byte> name, int value)
    {
        fixed (byte* property = name)
        {
            return FontconfigNative.AddInteger(pattern, property, value) != 0;
        }
    }
}
