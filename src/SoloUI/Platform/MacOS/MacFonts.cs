using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacFonts
{
    private const string _coreText = "/System/Library/Frameworks/CoreText.framework/CoreText";
    private static readonly nint _module = NativeLibrary.TryLoad(_coreText, out nint module) ? module : 0;
    private static readonly nint _family = Attribute("kCTFontFamilyNameAttribute");
    private static readonly nint _name = Attribute("kCTFontNameAttribute");
    private static readonly nint _style = Attribute("kCTFontStyleNameAttribute");
    private static readonly nint _url = Attribute("kCTFontURLAttribute");

    internal static FontFallbackCandidates Fallback(FontQuery query)
    {
        if (!Available) { return new([]); }
        using var scope = new MacAutoreleasePool();
        using var family = new MacString(query.Family);
        nint basis = CreateFont(family.Handle, 12, 0);
        if (basis == 0) { return new([]); }
        uint traits = (query.Italic ? 1u : 0u) | (query.Weight >= 600 ? 2u : 0u);
        nint matched = traits == 0 ? 0 : WithTraits(basis, 0, 0, traits, 3);
        try
        {
            nint languages = 0;
            if (query.Language is { Length: > 0 } language)
            {
                using var name = new MacString(language);
                languages = Get(Class("NSArray"), Selector("arrayWithObject:"), name.Handle);
            }
            return new(ReadFaces(Cascade(matched == 0 ? basis : matched, languages), null));
        }
        finally
        {
            if (matched != 0) { MacGraphics.Release(matched); }
            MacGraphics.Release(basis);
        }
    }

    internal static IReadOnlyList<SystemFontFace> Family(string family)
    {
        ArgumentNullException.ThrowIfNull(family);
        if (!Available || string.IsNullOrWhiteSpace(family)) { return []; }
        using var scope = new MacAutoreleasePool();
        nint available = CreateCollection(0);
        if (available == 0) { return []; }
        try { return ReadFaces(Matching(available), family); }
        finally { MacGraphics.Release(available); }
    }

    private static bool Available => _module != 0 && _name != 0 && _family != 0 && _url != 0;

    internal static IReadOnlyList<string> FamilyNames()
    {
        if (!Available) { return []; }
        using var scope = new MacAutoreleasePool();
        nint collection = CreateCollection(0);
        if (collection == 0) { return []; }
        try
        {
            nint descriptors = Matching(collection);
            if (descriptors == 0) { return []; }
            try
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                nuint count = (nuint)Get(descriptors, Selector("count"));
                for (nuint i = 0; i < count; i++)
                {
                    if (ReadAttribute(Get(descriptors, Selector("objectAtIndex:"), i), _family) is { Length: > 0 } family)
                    {
                        names.Add(family);
                    }
                }
                return names.ToArray();
            }
            finally { MacGraphics.Release(descriptors); }
        }
        finally { MacGraphics.Release(collection); }
    }

    private static nint Attribute(string name) =>
        _module != 0 && NativeLibrary.TryGetExport(_module, name, out nint address) ? *(nint*)address : 0;

    private static SystemFontFace[] ReadFaces(nint descriptors, string? family)
    {
        if (descriptors == 0) { return []; }
        var ordered = new List<SystemFontFace>();
        var known = new HashSet<SystemFontFace>();
        var indexes = new Dictionary<string, MacFontIdentity.Aliases>(StringComparer.Ordinal);
        try
        {
            nuint count = (nuint)Get(descriptors, Selector("count"));
            for (nuint i = 0; i < count; i++)
            {
                nint descriptor = Get(descriptors, Selector("objectAtIndex:"), i);
                if (family is not null && !string.Equals(ReadAttribute(descriptor, _family), family, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (FindFace(descriptor, indexes) is { } face && known.Add(face)) { ordered.Add(face); }
            }
        }
        finally { MacGraphics.Release(descriptors); }
        return ordered.ToArray();
    }

    private static SystemFontFace? FindFace(nint descriptor, Dictionary<string, MacFontIdentity.Aliases> indexes)
    {
        nint url = CopyAttribute(descriptor, _url);
        if (url == 0) { return null; }
        try
        {
            nint nativePath = Get(url, Selector("path"));
            if (nativePath == 0) { return null; }
            string path = MacServices.ReadString(nativePath);
            if (!Path.IsPathFullyQualified(path)) { return null; }
            if (!indexes.TryGetValue(path, out var names))
            {
                names = MacFontIdentity.Read(path);
                indexes.Add(path, names);
            }
            if (!names.TryName(ReadAttribute(descriptor, _name), out var alias) &&
                (_style == 0 || !names.TryStyle(ReadAttribute(descriptor, _family), ReadAttribute(descriptor, _style), out alias)))
            {
                return null;
            }
            // OneFont renders the physical face at its default coordinates.
            return alias.UsesDefaultMetrics ? new(path, alias.FaceIndex) : null;
        }
        finally { MacGraphics.Release(url); }
    }

    private static string? ReadAttribute(nint descriptor, nint key)
    {
        nint value = CopyAttribute(descriptor, key);
        if (value == 0) { return null; }
        try { return MacServices.ReadString(value); }
        finally { MacGraphics.Release(value); }
    }

    [LibraryImport(_coreText, EntryPoint = "CTFontCreateWithName")]
    private static partial nint CreateFont(nint family, double size, nint matrix);

    [LibraryImport(_coreText, EntryPoint = "CTFontCreateCopyWithSymbolicTraits")]
    private static partial nint WithTraits(nint basis, double size, nint matrix, uint value, uint mask);

    [LibraryImport(_coreText, EntryPoint = "CTFontCopyDefaultCascadeListForLanguages")]
    private static partial nint Cascade(nint font, nint languages);

    [LibraryImport(_coreText, EntryPoint = "CTFontCollectionCreateFromAvailableFonts")]
    private static partial nint CreateCollection(nint options);

    [LibraryImport(_coreText, EntryPoint = "CTFontCollectionCreateMatchingFontDescriptors")]
    private static partial nint Matching(nint collection);


    [LibraryImport(_coreText, EntryPoint = "CTFontDescriptorCopyAttribute")]
    private static partial nint CopyAttribute(nint descriptor, nint key);
}
