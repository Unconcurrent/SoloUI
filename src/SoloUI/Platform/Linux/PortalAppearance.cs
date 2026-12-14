using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static class PortalAppearance
{
    internal const string Namespace = "org.freedesktop.appearance";

    internal static bool TryReadAll(DbusMessage message, out SystemAppearance appearance)
    {
        appearance = default;
        var reader = message.Read();
        if (reader.Type != 'a' || !reader.TryContainer(out var namespaces) || reader.Type != 0)
        {
            return false;
        }

        while (namespaces.Type != 0)
        {
            if (namespaces.Type != 'e' || !namespaces.TryContainer(out var entry)
                || entry.Type != 's' || !entry.TryString(out string name) || entry.Type != 'a'
                || !entry.TryContainer(out var settings) || entry.Type != 0)
            {
                return false;
            }

            if (!string.Equals(name, Namespace, StringComparison.Ordinal))
            {
                continue;
            }

            while (settings.Type != 0)
            {
                if (settings.Type != 'e' || !settings.TryContainer(out var setting)
                    || setting.Type != 's' || !setting.TryString(out string key) || setting.Type != 'v'
                    || !setting.TryContainer(out var value) || setting.Type != 0)
                {
                    return false;
                }

                bool known = string.Equals(key, "color-scheme", StringComparison.Ordinal)
                    || string.Equals(key, "accent-color", StringComparison.Ordinal);
                if (known && !Apply(key, ref value, ref appearance))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static bool Apply(string key, ref DbusReader value, ref SystemAppearance appearance)
    {
        if (string.Equals(key, "color-scheme", StringComparison.Ordinal))
        {
            if (!value.TryUInt32(out uint scheme) || value.Type != 0)
            {
                return false;
            }

            appearance = appearance with { IsDark = scheme == 1 };
            return true; // Unknown values mean no preference, like zero.
        }

        if (!string.Equals(key, "accent-color", StringComparison.Ordinal) || value.Type != 'r'
            || !value.TryContainer(out var rgb) || !rgb.TryDouble(out double red)
            || !rgb.TryDouble(out double green) || !rgb.TryDouble(out double blue) || rgb.Type != 0 || value.Type != 0)
        {
            return false;
        }

        Color color = Valid(red) && Valid(green) && Valid(blue)
            ? Color.FromArgb(Channel(red), Channel(green), Channel(blue)) : Color.Empty;
        appearance = appearance with { Accent = color };
        return true;
    }

    private static bool Valid(double value) => double.IsFinite(value) && value >= 0 && value <= 1;

    private static int Channel(double value) => (int)Math.Floor((value * byte.MaxValue) + 0.5);
}
