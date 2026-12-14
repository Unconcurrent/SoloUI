using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using SoloUI.Designer;

[assembly: SupportedOSPlatform("browser")]

namespace SoloUI.Website;

internal static partial class BrowserHost
{
    private static BrowserApplication? _browser;
    private static readonly Dictionary<string, Window> _mounts = [];
    private static readonly Dictionary<string, DesignerSession> _designers = [];

    private static void Main() { }

    [JSExport]
    internal static string Start()
    {
        if (_browser is not null) { return string.Empty; }
        var result = BrowserApplication.Start();
        if (!result.IsSuccess) { return result.Error.Message; }
        _browser = result.Value;
        return string.Empty;
    }

    [JSExport]
    internal static string Mount(string key, string element, float width) =>
        MountWindow(element, () => ExampleCatalog.Create(key, Math.Max(180, (int)width)));

    [JSExport]
    internal static string MountComponents(string element, float width, float height, string layout, int columns) =>
        MountWindow(element, () => ExampleCatalog.Components(width, height,
            JsonSerializer.Deserialize(layout, WebsiteJson.Default.CatalogGeometry)
                ?? throw new ArgumentException("The catalog layout is missing."), columns));

    private static string MountWindow(string element, Func<Window> create)
    {
        if (_browser is not { } browser) { return "The browser runtime is not ready."; }
        if (_mounts.ContainsKey(element)) { return string.Empty; }
        Window? window = null;
        try
        {
            window = create();
            window.Theme = Theme.White;
            var result = browser.Mount(window, element);
            if (!result.IsSuccess) { window.Dispose(); return result.Error.Message; }
            _mounts.Add(element, window);
            return string.Empty;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException or PlatformException or JsonException)
        {
            window?.Dispose();
            return failure.Message;
        }
    }

    [JSExport]
    internal static void ConfigureComponents(string element, int columns)
    {
        if (_mounts.TryGetValue(element, out var window)) { ExampleCatalog.ConfigureComponents(window, columns); }
    }

    [JSExport]
    internal static void Shutdown()
    {
        foreach (var designer in _designers.Values) { designer.Dispose(); }
        _designers.Clear();
        foreach (var window in _mounts.Values) { window.Dispose(); }
        _mounts.Clear();
        _browser?.Dispose();
        _browser = null;
    }
}
