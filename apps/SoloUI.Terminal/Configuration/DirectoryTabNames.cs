namespace SoloUI.Terminal.Configuration;

internal readonly record struct TabNameDirectory(string Host, string Path)
{
    private const string _remotePrefix = "remote:";
    private static readonly string _host =
        (OperatingSystem.IsWindows() ? "windows:" : OperatingSystem.IsMacOS() ? "macos:" : "linux:") + Environment.MachineName;
    internal static readonly IEqualityComparer<TabNameDirectory> Comparer = new DirectoryComparer();
    internal bool IsRemote => Host.StartsWith(_remotePrefix, StringComparison.Ordinal);
    internal string DisplayPath => IsRemote ? Host[_remotePrefix.Length..] + ":" + Path : Path;

    internal static TabNameDirectory Remote(string host, string path)
    {
        string trimmed = path.TrimEnd('/');
        return new(_remotePrefix + host, trimmed.Length == 0 ? "/" : trimmed);
    }

    internal static TabNameDirectory? Local(string? path)
    {
        if (path is null || !System.IO.Path.IsPathFullyQualified(path)) return null;
        try
        {
            string full = System.IO.Path.GetFullPath(path);
            // A UNC share root is fully qualified with or without the final separator.
            bool unc = OperatingSystem.IsWindows() && full.StartsWith(@"\\", StringComparison.Ordinal) &&
                !full.StartsWith(@"\\?\", StringComparison.Ordinal) && !full.StartsWith(@"\\.\", StringComparison.Ordinal);
            return new(_host, unc ? full.TrimEnd('\\') : System.IO.Path.TrimEndingDirectorySeparator(full));
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    internal static TabNameDirectory FromProfile(string host, string path) =>
        DirectoryComparer.Hosts(_host).Equals(_host, host)
            ? Local(path) ?? throw new FormatException("tab-name needs a fully qualified directory.") : new(host, path);

    private sealed class DirectoryComparer : IEqualityComparer<TabNameDirectory>
    {
        public bool Equals(TabNameDirectory x, TabNameDirectory y) =>
            Hosts(x.Host).Equals(x.Host, y.Host) && Paths(x.Host).Equals(x.Path, y.Path);

        public int GetHashCode(TabNameDirectory value) =>
            HashCode.Combine(Hosts(value.Host).GetHashCode(value.Host), Paths(value.Host).GetHashCode(value.Path));

        internal static StringComparer Hosts(string host) => IsWindows(host) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        private static StringComparer Paths(string host) => Hosts(host);
        private static bool IsWindows(string host) => host.StartsWith("windows:", StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class DirectoryTabNames
{
    private readonly Dictionary<TabNameDirectory, string> _names = new(TabNameDirectory.Comparer);

    internal string? Find(TabNameDirectory directory) => _names.GetValueOrDefault(directory);

    internal void Read(ReadOnlySpan<char> line)
    {
        var (directory, name) = ReadEntry(line);
        if (name.Length == 0) _names.Remove(directory);
        else _names[directory] = name;
    }

    internal static (TabNameDirectory Directory, string Name) ReadEntry(ReadOnlySpan<char> line)
    {
        if (ProfileWords.Read(line) is not [var host, var path, var name] || string.IsNullOrWhiteSpace(host) ||
            string.IsNullOrWhiteSpace(path) || (name.Length != 0 && !IsValidName(name)))
        {
            throw new FormatException("tab-name needs a host, a directory and a name.");
        }
        return (TabNameDirectory.FromProfile(host, path), name);
    }

    internal static bool IsValidName(string name) => !string.IsNullOrWhiteSpace(name) &&
        !name.Any(char.IsControl);

    internal static string Format(TabNameDirectory directory, string? name)
    {
        if (name is not null && !IsValidName(name)) throw new FormatException("Enter a nonblank tab name on one line.");
        return Quote(directory.Host) + " " + Quote(directory.Path) + " " + Quote(name ?? "");
    }

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
