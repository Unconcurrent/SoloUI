using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using PackageConsumer;

[assembly: SupportedOSPlatform("browser")]

namespace BrowserConsumer;

internal static partial class Program
{
    private static BrowserApplication? _runtime;
    private static Window? _window;

    private static void Main()
    {
        var started = BrowserApplication.Start();
        if (!started.IsSuccess) { throw started.Error; }
        _runtime = started.Value;
        _runtime.EnableInspector();
    }

    [JSExport]
    internal static void SetTheme(string preference)
    {
        var runtime = _runtime ?? throw new InvalidOperationException("The application has not started.");
        runtime.Application.DefaultTheme = preference switch
        {
            "system" => Theme.Default,
            "light" => Theme.White,
            "dark" => Theme.Black,
            _ => throw new ArgumentOutOfRangeException(nameof(preference)),
        };
    }

    [JSExport]
    internal static string Mount(string elementId)
    {
        var runtime = _runtime ?? throw new InvalidOperationException("The application has not started.");
        if (_window is not null) { return "Close the current order window first."; }
        var window = OrderEditor.Create(runtime.Application,
            new OrderEditor.DocumentActions(owner => runtime.OpenTextDocumentAsync(owner, ".json"), runtime.SaveTextDocumentAsync));
        try
        {
            var result = runtime.Mount(window, elementId);
            if (!result.IsSuccess) { return result.Error.Message; }
            _window = window;
            return string.Empty;
        }
        finally
        {
            if (_window != window) { window.Dispose(); }
        }
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Boolean>>]
    internal static async Task<bool> Unmount()
    {
        if (_window is not { } window) { return true; }
        if (!await window.CloseAsync()) { return false; }
        await ReleaseAudio();
        _window = null;
        window.Dispose();
        return true;
    }

    [JSExport]
    internal static void Shutdown()
    {
        _runtime?.Dispose();
        _runtime = null;
        _window?.Dispose();
        _window = null;
    }
}
