using System.Drawing;
using System.Globalization;

namespace SoloUI.Terminal.Configuration;

internal static class TerminalProfileLoader
{
    internal const string Usage = "Usage: soloterm [--config FILE|NONE] [--directory DIR] [--title TEXT] " +
        "[--new-window] [--hold] [(-e|--) EXECUTABLE [ARG ...]]";

    internal static string[] ArgumentsForForwarding(string[] args)
    {
        int separator = Array.FindIndex(args, static argument => argument is "-e" or "--");
        if (separator < 0 || args[separator] == "-e") { return args; }

        // A running receiver may predate the -- spelling of the command boundary.
        var forwarded = (string[])args.Clone();
        forwarded[separator] = "-e";
        return forwarded;
    }

    internal static TerminalProfile? Load(string[] args, TextWriter diagnostics) => ReadLaunch(args, diagnostics)?.Profile;

    internal static TerminalLaunch? ReadLaunch(string[] args, TextWriter diagnostics, string? userConfigPath = null,
        string? callerDirectory = null)
    {
        string? config = null, directory = null, title = null;
        TerminalCommand? command = null;
        bool hold = false;
        bool newWindow = false;

        TerminalLaunch? Invalid(string message)
        {
            diagnostics.WriteLine(message);
            diagnostics.WriteLine($"{Usage}. Use --help for option details.");
            return null;
        }

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument is "-e" or "--")
            {
                if (++index == args.Length || string.IsNullOrWhiteSpace(args[index]))
                {
                    return Invalid($"{argument} requires an executable.");
                }
                command = new(args[index], Array.AsReadOnly(args[(index + 1)..]), hold);
                break;
            }
            if (argument == "--hold")
            {
                if (hold) { return Invalid("--hold was specified twice."); }
                hold = true;
                continue;
            }
            if (argument == "--new-window")
            {
                if (newWindow) { return Invalid("--new-window was specified twice."); }
                newWindow = true;
                continue;
            }

            int equals = argument.StartsWith("--", StringComparison.Ordinal) ? argument.IndexOf('=', StringComparison.Ordinal) : -1;
            string option = equals < 0 ? argument : argument[..equals];
            string? value = equals >= 0 ? argument[(equals + 1)..] : index + 1 < args.Length ? args[index + 1] : null;
            ref string? destination = ref config;
            switch (option)
            {
                case "--config" or "-c": break;
                case "--directory" or "--working-directory" or "-d": destination = ref directory; break;
                case "--title": destination = ref title; break;
                default: return Invalid($"Unknown terminal argument '{option}'.");
            }
            if (destination is not null) { return Invalid($"'{option}' was specified more than once, including aliases."); }
            if (string.IsNullOrWhiteSpace(value) || (equals < 0 && value.StartsWith('-')))
            {
                return Invalid($"'{option}' requires a value.");
            }
            destination = value;
            if (equals < 0) { index++; }
        }

        if (hold && command is null) { return Invalid("--hold requires a command after -e or --."); }

        try
        {
            directory = ResolveDirectory(directory, callerDirectory);
            userConfigPath ??= FindAutomaticPath();
            var profile = ReadConfiguration(ref config, userConfigPath, diagnostics, callerDirectory);
            return new(profile with { WorkingDirectory = directory }, config, title, command, userConfigPath, newWindow, callerDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Invalid($"Could not load terminal startup settings: {error.Message}");
        }
    }

    private static string? ResolveDirectory(string? directory, string? callerDirectory)
    {
        if (directory is null) { return null; }
        var full = callerDirectory is null ? Path.GetFullPath(directory) : Path.GetFullPath(directory, callerDirectory);
        if (!Directory.Exists(full)) { throw new DirectoryNotFoundException($"Terminal directory does not exist: {full}"); }
        return full;
    }

    private static TerminalProfile ReadConfiguration(ref string? config, string? userConfigPath, TextWriter diagnostics,
        string? callerDirectory)
    {
        if (config is null) { return ReadAutomatic(userConfigPath ?? throw MissingAutomaticDirectory(), diagnostics); }
        if (config == "NONE") { return new(); }
        config = callerDirectory is null ? Path.GetFullPath(config) : Path.GetFullPath(config, callerDirectory);
        using var input = File.OpenText(config);
        return Read(input, config, diagnostics);
    }

    internal static string AutomaticPath() => FindAutomaticPath() ?? throw MissingAutomaticDirectory();

    private static IOException MissingAutomaticDirectory() => new("The user configuration directory is unavailable.");

    private static string? FindAutomaticPath()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (root.Length != 0) { root = Path.Combine(root, "Library", "Application Support"); }
        }
        else
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (Path.IsPathFullyQualified(xdg ?? string.Empty)) { root = xdg!; }
            else if (root.Length != 0) { root = Path.Combine(root, ".config"); }
        }
        return Path.IsPathFullyQualified(root) ? Path.Combine(root, "soloterm", "config") : null;
    }

    internal static TerminalProfile ReadAutomatic(string path, TextWriter diagnostics)
    {
        try
        {
            using var input = File.OpenText(path);
            return Read(input, path, diagnostics);
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    internal static TerminalProfile Read(TextReader input, string source, TextWriter diagnostics)
    {
        var profile = new TerminalProfile();
        int number = 0;
        while (input.ReadLine() is { } line)
        {
            number++;
            var (key, value) = Split(line);
            if (key.Length == 0 || key[0] == '#') { continue; }
            try { profile = ReadSetting(profile, key, SettingValue(value)); }
            catch (FormatException error) { diagnostics.WriteLine($"{source}:{number}: {error.Message}"); }
        }
        return profile;
    }

    internal static ReadOnlySpan<char> SettingValue(ReadOnlySpan<char> value)
        => value.StartsWith("=") ? value[1..].TrimStart() : value;

    private static TerminalProfile ReadSetting(TerminalProfile profile, ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        switch (key)
        {
            case "font_family": return profile with { FontFamily = ReadFontFamily(value) };
            case "font_size": return profile with { FontSizePoints = ReadFontSizePoints(value) };
            case "foreground": return profile with { Foreground = ReadColor(key, value) };
            case "background": return profile with { Background = ReadColor(key, value) };
            case "background-opacity":
                return profile with { Backdrop = profile.Backdrop with { OpacityPercent = ReadBackdropPercent(key, value) } };
            case "background-blur":
                return profile with { Backdrop = profile.Backdrop with { BlurPercent = ReadBackdropPercent(key, value) } };
            case "selection-background": return profile with { SelectionBackground = ReadColor(key, value) };
            case "selection-foreground": return profile with { SelectionForeground = ReadColor(key, value) };
            case "palette": return ReadPalette(profile, value);
            case "exit_behavior": return profile with { ExitBehavior = ReadExitBehavior(value) };
            case "new_launch_behavior": return profile with { LaunchBehavior = ReadLaunchBehavior(value) };
            case "shell": return ReadShell(profile, value);
            case "default_shell": return profile with { DefaultShell = ReadSingleValue(value, key) };
            case "starting_directory_mode": return profile with { StartingDirectoryMode = ReadDirectoryMode(value) };
            case "starting_directory": return profile with { ManualDirectory = ReadSingleValue(value, key) };
            case "tab-name":
                profile.TabNames.Read(value);
                return profile;
            case "shortcut":
                profile.Actions.Configure(value);
                return profile;
            case "map":
                KittyShortcut.Bind(profile.Actions, value);
                return profile;
            case "keybind":
                KittyShortcut.BindGhostty(profile.Actions, value);
                return profile;
            default:
                throw new FormatException($"Unsupported Kitty setting '{key}'.");
        }
    }

    internal static TerminalExitBehavior ReadExitBehavior(ReadOnlySpan<char> value) => value switch
    {
        "keep-open" => TerminalExitBehavior.KeepOpen,
        "close-on-success" => TerminalExitBehavior.CloseOnSuccess,
        "always-close" => TerminalExitBehavior.AlwaysClose,
        _ => throw new FormatException("exit_behavior needs keep-open, close-on-success or always-close."),
    };

    internal static TerminalLaunchBehavior ReadLaunchBehavior(ReadOnlySpan<char> value) => value switch
    {
        "new-tab" => TerminalLaunchBehavior.NewTab,
        "new-instance" => TerminalLaunchBehavior.NewInstance,
        _ => throw new FormatException("new_launch_behavior needs new-tab or new-instance."),
    };

    internal static string ReadFontFamily(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) { throw new FormatException("font_family needs a family name."); }
        if (value[0] is not ('\'' or '"')) { return value.ToString(); }
        var words = ProfileWords.Read(value);
        if (words is [var name] && !string.IsNullOrWhiteSpace(name)) { return name; }
        throw new FormatException("font_family needs one family name.");
    }

    internal static bool TryReadFontSizePoints(ReadOnlySpan<char> value, out float points) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out points) && points is >= 6 and <= 36;

    private static float ReadFontSizePoints(ReadOnlySpan<char> value) => TryReadFontSizePoints(value, out float points)
        ? points : throw new FormatException("font_size needs a number from 6 to 36 points.");

    internal static int ReadBackdropPercent(ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int result) || result > 100)
        {
            throw new FormatException($"{key} needs a whole percentage from 0 to 100.");
        }
        return result;
    }

    internal static Color ReadColor(ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        if (value.Length is 4 or 7 && value[0] == '#' &&
            uint.TryParse(value[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
        {
            if (value.Length == 4) { rgb = (((rgb & 0xf00) << 8) | ((rgb & 0x0f0) << 4) | (rgb & 0x00f)) * 17; }
            return Color.FromArgb(unchecked((int)(0xff000000 | rgb)));
        }
        throw new FormatException($"{key} needs an RGB color in #RGB or #RRGGBB form.");
    }

    internal static (int Index, Color Color) ReadPaletteEntry(ReadOnlySpan<char> value)
    {
        int separator = value.IndexOf('=');
        if (separator <= 0 || !int.TryParse(value[..separator].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            || index is < 0 or >= 16)
        {
            throw new FormatException("palette needs an index from 0 to 15 followed by = and a color.");
        }
        return (index, ReadColor("palette", value[(separator + 1)..].Trim()));
    }

    private static TerminalProfile ReadPalette(TerminalProfile profile, ReadOnlySpan<char> value)
    {
        var (index, replacement) = ReadPaletteEntry(value);
        var colors = profile.Palette.ToArray();
        colors[index] = replacement;
        return profile with { Palette = Array.AsReadOnly(colors) };
    }

    private static StartingDirectoryMode ReadDirectoryMode(ReadOnlySpan<char> value) => value switch
    {
        "inherited" => StartingDirectoryMode.Inherited,
        "manual" => StartingDirectoryMode.Manual,
        _ => throw new FormatException("starting_directory_mode needs inherited or manual."),
    };

    private static string ReadSingleValue(ReadOnlySpan<char> value, ReadOnlySpan<char> key)
    {
        if (ProfileWords.Read(value) is [var parsed] && !string.IsNullOrWhiteSpace(parsed)) { return parsed; }
        throw new FormatException($"{key} needs one value.");
    }

    private static TerminalProfile ReadShell(TerminalProfile profile, ReadOnlySpan<char> value)
    {
        var words = ProfileWords.Read(value);
        if (words is ["."]) { return profile with { Shell = null, ShellArguments = null }; }
        if (words.Count == 0 || string.IsNullOrWhiteSpace(words[0]) || words[0] == ".")
        {
            throw new FormatException("shell needs an executable followed by its arguments, or . to use the default.");
        }

        return profile with { Shell = words[0], ShellArguments = Array.AsReadOnly(words.Skip(1).ToArray()) };
    }

    internal static (string Key, string Value) Split(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        int index = 0;
        while (index < text.Length && !char.IsWhiteSpace(text[index])) { index++; }
        return (text[..index].ToString(), text[index..].Trim().ToString());
    }
}
