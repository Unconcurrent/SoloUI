namespace SoloUI.Drawing;

/// <summary>Provides the bundled Lucide catalogue as immutable icons.</summary>
public static partial class Lucide
{
    private static readonly object _gate = new();

    /// <summary>Gets the catalogue's case-sensitive, hyphenated icon names.</summary>
    public static IReadOnlyList<string> Names => _names;

    /// <summary>Gets a shared catalogue icon by name, using a fixed 1.75 logical output stroke when drawn.</summary>
    /// <exception cref="ArgumentException">The name is absent from the bundled catalogue.</exception>
    public static Icon Get(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        int index = Array.BinarySearch(_catalogNames, name, StringComparer.Ordinal);
        if (index < 0)
        {
            throw new ArgumentException("The icon name is absent from the Lucide catalogue.", nameof(name));
        }
        lock (_gate)
        {
            WeakReference<Icon>? reference = Parsed[index];
            if (reference is not null && reference.TryGetTarget(out Icon? cached)) { return cached; }
            using Stream stream = typeof(Lucide).Assembly.GetManifestResourceStream("SoloUI.Lucide." + name + ".svg")
                ?? throw new InvalidOperationException("The bundled icon resource is missing.");
            using StreamReader reader = new(stream);
            Icon icon = new(SvgDocument.Parse(reader.ReadToEnd()), catalogue: true)
            {
                Origin = new(ArtworkOriginKind.Lucide, name, isVector: true),
            };
            if (reference is null) { Parsed[index] = new(icon); }
            else { reference.SetTarget(icon); }
            return icon;
        }
    }

    // The names and weak slots are bounded by the catalogue. Consumers own the parsed artwork they retain.
    private static WeakReference<Icon>?[] Parsed => field ??= new WeakReference<Icon>?[_catalogNames.Length];
}
