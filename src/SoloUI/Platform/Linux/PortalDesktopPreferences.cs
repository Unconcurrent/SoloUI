using System.Globalization;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// KDE exports these native settings through the standard Settings portal. The
// server resolves its own config inheritance; the client consumes numeric data.
[SupportedOSPlatform("linux")]
internal static class PortalDesktopPreferences
{
    internal const string Namespace = "org.kde.kdeglobals.KDE";

    internal static bool TryReadAll(DbusMessage message, LinuxDesktopPreferences previous,
        int preserveKeys, out LinuxDesktopPreferences preferences)
    {
        preferences = previous;
        var reader = message.Read();
        if (reader.Type != 'a' || !reader.TryContainer(out var namespaces) || reader.Type != 0)
        {
            return false;
        }

        while (namespaces.Type != 0)
        {
            if (namespaces.Type != 'e' || !namespaces.TryContainer(out var entry)
                || !entry.TryString(out string name) || entry.Type != 'a'
                || !entry.TryContainer(out var settings) || entry.Type != 0)
            {
                return false;
            }

            if (!string.Equals(name, Namespace, StringComparison.Ordinal))
            {
                continue;
            }

            if (!ReadNamespace(ref settings, preserveKeys, ref preferences))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ReadNamespace(ref DbusReader settings, int preserveKeys, ref LinuxDesktopPreferences preferences)
    {
        while (settings.Type != 0)
        {
            if (settings.Type != 'e' || !settings.TryContainer(out var entry)
                || !entry.TryString(out string key) || entry.Type != 'v'
                || !entry.TryContainer(out var value) || entry.Type != 0)
            {
                return false;
            }

            if ((LinuxDesktopPreferences.KeyMask(key) & preserveKeys) == 0)
            {
                _ = Apply(key, ref value, ref preferences);
            }
        }

        return true;
    }

    internal static bool Apply(string key, ref DbusReader value, ref LinuxDesktopPreferences preferences)
    {
        if (LinuxDesktopPreferences.KeyMask(key) == 0)
        {
            return false;
        }

        int number;
        if (value.Type == 'i')
        {
            if (!value.TryInt32(out number))
            {
                return false;
            }
        }
        else if (value.Type == 'u')
        {
            if (!value.TryUInt32(out uint unsigned) || unsigned > int.MaxValue)
            {
                return false;
            }

            number = (int)unsigned;
        }
        else if (value.Type != 's' || !value.TryString(out string text)
            || !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
        {
            return false;
        }

        if (number < 0 || value.Type != 0)
        {
            return false;
        }

        preferences = preferences.Apply(key, number);
        return true;
    }
}
