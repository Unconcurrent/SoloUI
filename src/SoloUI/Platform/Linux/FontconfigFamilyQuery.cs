using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

// Listing an unsubstituted family is deliberately separate from fallback
// matching, which returns a useful chain even when that family does not exist.
[SupportedOSPlatform("linux")]
internal static unsafe class FontconfigFamilyQuery
{
    internal static IReadOnlyList<string> Names(nint config)
    {
        nint pattern = FontconfigNative.CreatePattern();
        if (pattern == 0) { return []; }
        nint objects = 0;
        nint set = 0;
        try
        {
            objects = FontconfigNative.CreateObjectSet();
            if (objects == 0) { return []; }
            fixed (byte* property = "family\0"u8)
            {
                if (FontconfigNative.AddObject(objects, property) == 0) { return []; }
                set = FontconfigNative.List(config, pattern, objects);
                if (set == 0) { return []; }
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var fonts = (FontconfigSet*)set;
                for (int i = 0; i < fonts->Count; i++)
                {
                    if (FontconfigNative.GetString(fonts->Fonts[i], property, 0, out nint value) == 0 &&
                        Marshal.PtrToStringUTF8(value) is { Length: > 0 } family)
                    {
                        names.Add(family);
                    }
                }
                return names.ToArray();
            }
        }
        finally
        {
            if (set != 0) { FontconfigNative.DestroySet(set); }
            if (objects != 0) { FontconfigNative.DestroyObjectSet(objects); }
            FontconfigNative.DestroyPattern(pattern);
        }
    }

    // The successful set belongs to the caller, which destroys it after copying descriptors.
    internal static Result<nint, PlatformException> List(nint config, string family)
    {
        ArgumentException.ThrowIfNullOrEmpty(family);
        if (family.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A font family cannot contain a NUL character.", nameof(family));
        }

        nint pattern = FontconfigNative.CreatePattern();
        if (pattern == 0)
        {
            return new(new PlatformException("The system could not allocate a font family request."));
        }

        nint objects = 0;
        try
        {
            objects = FontconfigNative.CreateObjectSet();
            if (objects == 0 || !Prepare(pattern, objects, family))
            {
                return new(new PlatformException("The system could not prepare a font family request."));
            }

            // No FcConfigSubstitute or FcDefaultSubstitute: a fallback or generic
            // alias must not make a nonexistent literal family appear installed.
            nint fonts = FontconfigNative.List(config, pattern, objects);
            if (fonts == 0)
            {
                return new(new PlatformException("The system could not query installed font families."));
            }

            return new(fonts);
        }
        finally
        {
            if (objects != 0)
            {
                FontconfigNative.DestroyObjectSet(objects);
            }

            FontconfigNative.DestroyPattern(pattern);
        }
    }

    private static bool Prepare(nint pattern, nint objects, string family)
    {
        byte[] name = Encoding.UTF8.GetBytes(family + '\0');
        fixed (byte* property = "family\0"u8)
        fixed (byte* text = name)
        {
            if (FontconfigNative.AddString(pattern, property, text) == 0)
            {
                return false;
            }
        }

        fixed (byte* property = "outline\0"u8)
        {
            if (FontconfigNative.AddBoolean(pattern, property, 1) == 0)
            {
                return false;
            }
        }

        fixed (byte* property = "fontformat\0"u8)
        {
            if (FontconfigNative.AddObject(objects, property) == 0)
            {
                return false;
            }
        }

        return AddDescriptorProperties(objects);
    }

    internal static bool Matches(nint pattern, string family)
    {
        fixed (byte* property = "family\0"u8)
        {
            for (int index = 0; FontconfigNative.GetString(pattern, property, index, out nint value) == 0; index++)
            {
                // Fontconfig matching ignores spaces. Only a literal catalog
                // name, including an alternate/localized name, proves existence.
                if (string.Equals(Marshal.PtrToStringUTF8(value), family, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool AddDescriptorProperties(nint objects)
    {
        fixed (byte* property = "family\0"u8)
        {
            if (FontconfigNative.AddObject(objects, property) == 0)
            {
                return false;
            }
        }

        fixed (byte* property = "file\0"u8)
        {
            if (FontconfigNative.AddObject(objects, property) == 0)
            {
                return false;
            }
        }

        fixed (byte* property = "index\0"u8)
        {
            if (FontconfigNative.AddObject(objects, property) == 0)
            {
                return false;
            }
        }

        fixed (byte* property = "outline\0"u8)
        {
            return FontconfigNative.AddObject(objects, property) != 0;
        }
    }
}
