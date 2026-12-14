namespace SoloUI.Text;

/// <summary>Access to the bundled and installed font families of one application.</summary>
public sealed class FontCatalogue
{
    private readonly Application _application;

    internal FontCatalogue(Application application) => _application = application;

    /// <summary>Checks whether a literal family is in the current catalogue, without loading a face or using fallback.</summary>
    /// <param name="family">A nonblank family name.</param>
    /// <returns>Whether that family has a catalogue entry. A face may still fail to load.</returns>
    public bool ContainsFamily(string family) => _application.ReadyFonts.ContainsFamily(family);

    internal long ValidationRevision => _application.ReadyFonts.Generation;

    internal event Action? FaceRejected
    {
        add => _application.ReadyFonts.FaceRejected += value;
        remove => _application.FontResources.FaceRejected -= value;
    }

    internal bool CanRenderFamily(Font font, ReadOnlySpan<char> specimen)
    {
        var registry = _application.ReadyFonts;
        if (registry.ResolveFamily(font) is null) { return false; }
        // The run validates lazy outlines. Missing glyphs can still use ordinary character fallback.
        new TextRunBuilder(registry).BuildInto(specimen, font, new TextRunBuffer());
        return registry.ResolveFamily(font) is not null;
    }

    internal IReadOnlyList<string> InstalledFamilies() => _application.Platform.Services.GetFontFamilyNames();
}
