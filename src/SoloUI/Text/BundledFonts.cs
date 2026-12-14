using OneFont;

namespace SoloUI.Text;

internal sealed class BundledFonts(Func<string, byte[]>? readResource = null, FontWorkingSet? workingSet = null)
{
    internal const string TextSymbolsFamily = "Noto Sans Symbols 2";

    private static readonly string[] _weights =
        ["Thin", "ExtraLight", "Light", "Regular", "Medium", "SemiBold", "Bold", "ExtraBold", "Black"];
    private static readonly BundledFace[] _catalog = CreateCatalog();
    private readonly Dictionary<Variant, FontFace?> _faces = [];

    internal static ReadOnlySpan<BundledFace> Catalog => _catalog;

    internal Exception? FirstFailure { get; private set; }
    internal long CatalogueBytes => 96L * _faces.Count;
    internal FontFace Default => Load(new(Family.Inter, 400, false)) ?? throw MissingFont();
    internal FontFace Emoji => TryGetEmoji() ?? throw MissingFont();
    internal FontFace? TryGetEmoji() => Load(new(Family.NotoEmoji, 400, false));
    internal FontFace? TryGetColorEmoji() => Load(new(Family.Twemoji, 400, false));
    internal FontFace? TryGetTextSymbols() => Load(new(Family.NotoSansSymbols2, 400, false));
    internal FontFace? GetFace(Font request) => GetFace(request.Family, request.Weight, request.Style);

    internal FontFace? GetFace(string name, int requestedWeight, FontStyle style)
    {
        Family family;
        if (string.Equals(name, "Inter", StringComparison.OrdinalIgnoreCase)) { family = Family.Inter; }
        else if (string.Equals(name, "JetBrains Mono", StringComparison.OrdinalIgnoreCase)) { family = Family.JetBrainsMono; }
        else if (string.Equals(name, "Noto Emoji", StringComparison.OrdinalIgnoreCase)) { return TryGetEmoji(); }
        else if (string.Equals(name, "Twemoji Mozilla", StringComparison.OrdinalIgnoreCase)) { return TryGetColorEmoji(); }
        else if (string.Equals(name, TextSymbolsFamily, StringComparison.OrdinalIgnoreCase)) { return TryGetTextSymbols(); }
        else { return null; }

        int weight = Math.Clamp((requestedWeight + 50) / 100, 1, family == Family.Inter ? 9 : 8) * 100;
        return Load(new(family, weight, style == FontStyle.Italic));
    }

    private static BundledFace[] CreateCatalog()
    {
        BundledFace[] catalog = new BundledFace[37];
        int index = 0;
        for (int style = 0; style < 2; style++)
        {
            for (int weight = 100; weight <= 900; weight += 100) { catalog[index++] = new("Inter", weight, (FontStyle)style); }
            for (int weight = 100; weight <= 800; weight += 100) { catalog[index++] = new("JetBrains Mono", weight, (FontStyle)style); }
        }

        catalog[index++] = new("Noto Emoji", 400, FontStyle.Regular);
        catalog[index++] = new("Twemoji Mozilla", 400, FontStyle.Regular);
        catalog[index] = new(TextSymbolsFamily, 400, FontStyle.Regular);
        return catalog;
    }

    private FontFace? Load(Variant variant)
    {
        if (_faces.TryGetValue(variant, out FontFace? face)) { return face; }
        string name;
        if (variant.Family == Family.NotoEmoji) { name = "NotoEmoji[wght]"; }
        else if (variant.Family == Family.Twemoji) { name = "Twemoji.Mozilla"; }
        else if (variant.Family == Family.NotoSansSymbols2) { name = "NotoSansSymbols2-Regular"; }
        else
        {
            string family = variant.Family == Family.Inter ? "Inter" : "JetBrainsMono";
            string style = variant.Weight == 400 && variant.Italic ? "Italic"
                : _weights[(variant.Weight / 100) - 1] + (variant.Italic ? "Italic" : "");
            name = family + "-" + style;
        }

        try
        {
            byte[] data = readResource is null ? ReadEmbeddedResource(name) : readResource(name);
            face = FontFace.Load(data);
            workingSet?.Track(data);
            workingSet?.Track(face);
        }
        catch (IOException error) { FirstFailure ??= error; }
        catch (UnauthorizedAccessException error) { FirstFailure ??= error; }
        catch (FontFormatException error) { FirstFailure ??= error; }
        catch (OverflowException error) { FirstFailure ??= error; }
        _faces.Add(variant, face);
        return face;
    }

    private static byte[] ReadEmbeddedResource(string name)
    {
        using Stream input = typeof(BundledFonts).Assembly.GetManifestResourceStream("SoloUI.Fonts." + name + ".ttf")
            ?? throw new FileNotFoundException("A bundled font resource is missing.", name);
        byte[] data = new byte[checked((int)input.Length)];
        input.ReadExactly(data);
        return data;
    }

    private ResourceUnavailableException MissingFont()
        => ResourceUnavailableException.ForFrameworkResource("The bundled font could not be loaded.", FirstFailure);

    private enum Family { Inter, JetBrainsMono, NotoEmoji, Twemoji, NotoSansSymbols2 }
    private readonly record struct Variant(Family Family, int Weight, bool Italic);
}

internal readonly record struct BundledFace(string Family, int Weight, FontStyle Style);
