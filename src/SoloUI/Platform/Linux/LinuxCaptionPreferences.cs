using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal static class LinuxCaptionPreferences
{
    internal static ClientCaptionStyle Read()
    {
        string[] desktops = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':');
        if (desktops.Contains("KDE", StringComparer.OrdinalIgnoreCase)) { return KWinCaptionPreferences.Read(); }
        if (desktops.Contains("GNOME", StringComparer.OrdinalIgnoreCase) && LinuxGSettings.ReadButtonLayout() is { } layout)
        {
            int separator = layout.IndexOf(':', StringComparison.Ordinal);
            if (separator >= 0)
            {
                return new(ClientCaptionAppearance.Gnome,
                    GnomeButtons(layout[..separator]), GnomeButtons(layout[(separator + 1)..]));
            }
        }

        return ClientCaptionStyle.Default;
    }

    private static string GnomeButtons(string group)
    {
        var buttons = new System.Text.StringBuilder();
        foreach (string token in group.Split(',', StringSplitOptions.TrimEntries))
        {
            char button = token switch
            {
                "menu" => 'M',
                "minimize" => 'I',
                "maximize" => 'A',
                "close" => 'X',
                _ => '\0',
            };
            if (button != '\0') { buttons.Append(button); }
        }
        return buttons.ToString();
    }

}

internal static partial class LinuxGSettings
{
    private const string _key = "button-layout";

    internal static string? ReadButtonLayout()
    {
        try
        {
            nint source = GetDefaultSource();
            if (source == 0) { return null; }
            nint schema = Lookup(source, "org.gnome.desktop.wm.preferences", 1);
            if (schema == 0) { return null; }
            try
            {
                if (HasKey(schema, _key) == 0) { return null; }
                nint settings = NewSettings(schema, 0, 0);
                if (settings == 0) { return null; }
                try
                {
                    nint value = GetString(settings, _key);
                    try { return Marshal.PtrToStringUTF8(value); }
                    finally { Free(value); }
                }
                finally { Unref(settings); }
            }
            finally { UnrefSchema(schema); }
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_settings_schema_source_get_default")]
    private static partial nint GetDefaultSource();

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_settings_schema_source_lookup", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Lookup(nint source, string schema, int recursive);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_settings_schema_has_key", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int HasKey(nint schema, string key);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_settings_new_full")]
    private static partial nint NewSettings(nint schema, nint backend, nint path);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_settings_get_string", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetString(nint settings, string key);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_settings_schema_unref")]
    private static partial void UnrefSchema(nint schema);

    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")]
    private static partial void Unref(nint settings);

    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_free")]
    private static partial void Free(nint pointer);
}
