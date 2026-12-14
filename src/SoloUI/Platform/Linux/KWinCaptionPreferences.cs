using System.Drawing;
using System.Globalization;

namespace SoloUI.Platform.Linux;

internal static class KWinCaptionPreferences
{
    internal static ClientCaptionStyle Read()
    {
        const string decoration = "[org.kde.kdecoration2]";
        string roots = Environment.GetEnvironmentVariable("XDG_CONFIG_DIRS") ?? "/etc/xdg";
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string home = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(user, ".config");
        var directories = roots.Split(':', StringSplitOptions.RemoveEmptyEntries).Reverse().Append(home).ToArray();
        var settings = ReadConfig(directories, "kwinrc", decoration);
        string left = settings.GetValueOrDefault((decoration, "ButtonsOnLeft"), "MS");
        string right = settings.GetValueOrDefault((decoration, "ButtonsOnRight"), "IAX");
        return settings.GetValueOrDefault((decoration, "library")) is null or "org.kde.breeze"
            ? new(ClientCaptionAppearance.Breeze, left, right, ReadBreeze(directories))
            : new(ClientCaptionAppearance.Portable, left, right);
    }

    private static BreezeCaption ReadBreeze(string[] directories)
    {
        const string header = "[Colors:Header]";
        const string inactiveHeader = "[Colors:Header][Inactive]";
        const string wm = "[WM]";
        const string window = "[Colors:Window]";
        const string common = "[Common]";
        var colors = ReadConfig(directories, "kdeglobals", header, inactiveHeader, wm, window);
        var settings = ReadConfig(directories, "breezerc", common);
        var defaults = BreezeCaption.Default;
        bool hasHeader = colors.ContainsKey((header, "BackgroundNormal"));
        var active = hasHeader
            ? new CaptionColors(ReadColor(header, "BackgroundNormal", defaults.Active.Background),
                ReadColor(header, "ForegroundNormal", defaults.Active.Foreground))
            : new CaptionColors(ReadColor(wm, "activeBackground", defaults.Active.Background),
                ReadColor(wm, "activeForeground", defaults.Active.Foreground));
        var inactive = hasHeader
            ? new CaptionColors(ReadColor(inactiveHeader, "BackgroundNormal", active.Background),
                ReadColor(inactiveHeader, "ForegroundNormal", active.Foreground))
            : new CaptionColors(ReadColor(wm, "inactiveBackground", defaults.Inactive.Background),
                ReadColor(wm, "inactiveForeground", defaults.Inactive.Foreground));
        var warning = ReadColor(hasHeader ? header : window, "ForegroundNegative", defaults.Warning);
        float size = settings.GetValueOrDefault((common, "ButtonSize")) switch
        {
            "ButtonTiny" or "0" => 12,
            "ButtonSmall" or "1" => 18,
            "ButtonLarge" or "3" => 30,
            "ButtonVeryLarge" or "4" => 42,
            _ => defaults.ButtonSize,
        };
        return new(active, inactive, warning, size, Enabled("OutlineCloseButton"), Enabled("DrawBackgroundGradient"));

        bool Enabled(string key) => bool.TryParse(settings.GetValueOrDefault((common, key)), out bool value) && value;

        Color ReadColor(string group, string key, Color fallback)
        {
            var value = colors.GetValueOrDefault((group, key)).AsSpan();
            Span<Range> channels = stackalloc Range[4];
            int count = value.Split(channels, ',', StringSplitOptions.TrimEntries);
            return count is 3 or 4 &&
                byte.TryParse(value[channels[0]], NumberStyles.None, CultureInfo.InvariantCulture, out byte red) &&
                byte.TryParse(value[channels[1]], NumberStyles.None, CultureInfo.InvariantCulture, out byte green) &&
                byte.TryParse(value[channels[2]], NumberStyles.None, CultureInfo.InvariantCulture, out byte blue)
                ? Color.FromArgb(red, green, blue) : fallback;
        }
    }

    private static Dictionary<(string Group, string Key), string> ReadConfig(string[] directories, string name,
        params string[] groups)
    {
        var entries = new Dictionary<(string, string), string>();
        foreach (string directory in directories)
        {
            if (!Path.IsPathFullyQualified(directory)) { continue; }
            try
            {
                using var file = new FileStream(Path.Combine(directory, name), FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                if (file.Length > 256 * 1024) { continue; }
                using var reader = new StreamReader(file);
                string? group = null;
                while (reader.ReadLine() is { } entry)
                {
                    var line = entry.AsSpan().Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        group = FindGroup(groups, line);
                        continue;
                    }
                    int separator = line.IndexOf('=');
                    if (group is not null && separator > 0 && line[0] != '#')
                    {
                        entries[(group, line[..separator].Trim().ToString())] = line[(separator + 1)..].Trim().ToString();
                    }
                }
            }
            catch (IOException) { } // Desktop preferences are optional.
            catch (UnauthorizedAccessException) { }
        }
        return entries;
    }

    private static string? FindGroup(string[] groups, ReadOnlySpan<char> line)
    {
        foreach (string group in groups)
        {
            if (line.SequenceEqual(group)) { return group; }
        }
        return null;
    }
}
