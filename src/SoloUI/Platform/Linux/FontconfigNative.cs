using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FontconfigSet
{
    internal int Count;
    internal int Capacity;
    internal nint* Fonts;
}

internal static unsafe partial class FontconfigNative
{
    private const string _library = "libfontconfig.so.1";

    [LibraryImport(_library, EntryPoint = "FcInitLoadConfigAndFonts")]
    internal static partial nint LoadConfig();

    [LibraryImport(_library, EntryPoint = "FcConfigDestroy")]
    internal static partial void DestroyConfig(nint config);

    [LibraryImport(_library, EntryPoint = "FcConfigGetSysRoot")]
    internal static partial nint GetSysRoot(nint config);

    [LibraryImport(_library, EntryPoint = "FcPatternCreate")]
    internal static partial nint CreatePattern();

    [LibraryImport(_library, EntryPoint = "FcPatternDestroy")]
    internal static partial void DestroyPattern(nint pattern);

    [LibraryImport(_library, EntryPoint = "FcPatternAddString")]
    internal static partial int AddString(nint pattern, byte* name, byte* value);

    [LibraryImport(_library, EntryPoint = "FcPatternAddInteger")]
    internal static partial int AddInteger(nint pattern, byte* name, int value);

    [LibraryImport(_library, EntryPoint = "FcPatternAddBool")]
    internal static partial int AddBoolean(nint pattern, byte* name, int value);

    [LibraryImport(_library, EntryPoint = "FcConfigSubstitute")]
    internal static partial int Substitute(nint config, nint pattern, int kind);

    [LibraryImport(_library, EntryPoint = "FcDefaultSubstitute")]
    internal static partial void SubstituteDefaults(nint pattern);

    [LibraryImport(_library, EntryPoint = "FcWeightFromOpenType")]
    internal static partial int GetWeight(int openTypeWeight);

    [LibraryImport(_library, EntryPoint = "FcFontSort")]
    internal static partial nint Sort(nint config, nint pattern, int trim, nint characterSet, out int result);

    [LibraryImport(_library, EntryPoint = "FcFontSetDestroy")]
    internal static partial void DestroySet(nint set);

    [LibraryImport(_library, EntryPoint = "FcObjectSetCreate")]
    internal static partial nint CreateObjectSet();

    [LibraryImport(_library, EntryPoint = "FcObjectSetAdd")]
    internal static partial int AddObject(nint set, byte* name);

    [LibraryImport(_library, EntryPoint = "FcObjectSetDestroy")]
    internal static partial void DestroyObjectSet(nint set);

    [LibraryImport(_library, EntryPoint = "FcFontList")]
    internal static partial nint List(nint config, nint pattern, nint objects);

    [LibraryImport(_library, EntryPoint = "FcFontRenderPrepare")]
    internal static partial nint PrepareFace(nint config, nint request, nint font);

    [LibraryImport(_library, EntryPoint = "FcPatternGetString")]
    internal static partial int GetString(nint pattern, byte* name, int index, out nint value);

    [LibraryImport(_library, EntryPoint = "FcPatternGetInteger")]
    internal static partial int GetInteger(nint pattern, byte* name, int index, out int value);

    [LibraryImport(_library, EntryPoint = "FcPatternGetBool")]
    internal static partial int GetBoolean(nint pattern, byte* name, int index, out int value);
}
