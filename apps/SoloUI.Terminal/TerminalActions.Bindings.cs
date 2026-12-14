using SoloUI.Input;
using SoloUI.Terminal.Configuration;

namespace SoloUI.Terminal;

internal enum ShortcutFocus { Terminal, Window, Find }

internal sealed partial class TerminalActions
{
    private readonly List<TerminalShortcutBinding> _imported = [];
    private readonly Dictionary<string, TerminalShortcutOverride> _configured = new(StringComparer.Ordinal);
    private Dictionary<TerminalChord, TerminalShortcutBinding>? _resolved;

    internal IEnumerable<string> ConfiguredIds => _configured.Keys;

    internal void Bind(TerminalChord chord, TerminalAction? action, string origin = "Profile")
    {
        _imported.Add(new(chord, action?.ToString(), origin));
        _resolved = null;
    }

    internal void Configure(ReadOnlySpan<char> value)
    {
        var (id, rule) = TerminalShortcutOverride.Read(value);
        Configure(id, rule);
    }

    internal void Configure(string id, TerminalShortcutOverride rule)
    {
        // Move a repeated entry to the end so precedence follows the file.
        _configured.Remove(id);
        _configured.Add(id, rule);
        _resolved = null;
    }

    internal TerminalActions Draft()
    {
        var draft = new TerminalActions(_standard == _macDefaults);
        draft._imported.AddRange(_imported);
        foreach (var (id, rule) in _configured) draft._configured.Add(id, rule);
        return draft;
    }

    internal TerminalShortcutOverride? Setting(string id) =>
        _configured.TryGetValue(id, out var rule) ? rule : null;

    internal TerminalShortcutBinding? Resolve(TerminalChord chord) =>
        Resolved.TryGetValue(chord, out var binding) ? binding : null;

    internal TerminalAction? Find(Key key, KeyModifiers modifiers) =>
        TerminalShortcutCatalog.BuiltIn(Resolve(new(key, modifiers))?.CommandId);

    internal Shortcut? Hint(TerminalAction action)
    {
        string id = action.ToString();
        foreach (var binding in Resolved.Values)
            if (binding.CommandId == id) return binding.Chord.Shortcut;
        return null;
    }

    internal IEnumerable<TerminalShortcutBinding> Candidates(string id)
    {
        foreach (var (chord, action) in _standard)
            if (action.ToString() == id) yield return new(chord, id, "Platform default");
        foreach (var binding in _imported)
            if (binding.CommandId == id) yield return binding;
        if (_configured.TryGetValue(id, out var rule))
            foreach (var chord in rule.Chords) yield return new(chord, id, "Settings");
    }

    internal TerminalChord[] Effective(string id) => Resolved.Values
        .Where(binding => binding.CommandId == id).Select(binding => binding.Chord).ToArray();

    internal bool IsEffective(TerminalShortcutBinding binding) => Resolve(binding.Chord) == binding;

    private Dictionary<TerminalChord, TerminalShortcutBinding> Resolved => _resolved ??= ResolveAll();

    private Dictionary<TerminalChord, TerminalShortcutBinding> ResolveAll()
    {
        Dictionary<TerminalChord, TerminalShortcutBinding> result = [];
        foreach (var (chord, action) in _standard) result[chord] = new(chord, action.ToString(), "Platform default");
        foreach (var binding in _imported) result[binding.Chord] = binding;
        foreach (string id in _configured.Keys)
        {
            foreach (var binding in result.Values.Where(binding => binding.CommandId == id).ToArray())
                result.Remove(binding.Chord);
        }
        foreach (var (id, rule) in _configured)
        {
            if (rule.Defaults)
            {
                foreach (var (chord, action) in _standard)
                    if (action.ToString() == id) result[chord] = new(chord, id, "Platform default");
            }
            else
            {
                foreach (var chord in rule.Chords) result[chord] = new(chord, id, "Settings");
            }
        }
        return result;
    }
}

internal readonly record struct TerminalShortcutBinding(TerminalChord Chord, string? CommandId, string Origin);

internal readonly record struct TerminalShortcutOverride(bool Defaults, TerminalChord[] Chords)
{
    internal string ConfigText => Defaults ? "default" : Chords.Length == 0 ? "none" :
        string.Join(',', Chords.Select(chord => chord.ConfigText));

    internal static (string Id, TerminalShortcutOverride Rule) Read(ReadOnlySpan<char> value)
    {
        var (id, raw) = TerminalProfileLoader.Split(value);
        if (TerminalShortcutCatalog.BuiltIn(id) is null && !id.StartsWith("extension:", StringComparison.Ordinal))
            throw new FormatException($"Unknown shortcut command '{id}'.");
        if (raw.SequenceEqual("default")) return (id, new(true, []));
        if (raw.SequenceEqual("none")) return (id, new(false, []));
        var chords = raw.ToString().Split(',', StringSplitOptions.TrimEntries)
            .Select(KittyShortcut.ReadChord).Distinct().ToArray();
        return (id, new(false, chords));
    }
}
