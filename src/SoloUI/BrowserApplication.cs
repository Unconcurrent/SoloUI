using System.Globalization;
using System.Runtime.Versioning;
using SoloUI.Platform.Browser;

namespace SoloUI;

/// <summary>Runs one SoloUI application inside a browser WebAssembly runtime.</summary>
[SupportedOSPlatform("browser")]
public sealed partial class BrowserApplication : IDisposable
{
    private readonly BrowserPlatform _platform;
    private bool _disposed;

    private BrowserApplication(BrowserPlatform platform, Application application)
    {
        _platform = platform;
        Application = application;
    }

    /// <summary>Gets the application that owns fonts, dispatch, services and the mounted windows.</summary>
    public Application Application { get; }

    /// <summary>Starts the application after the JavaScript module has attached to the WebAssembly runtime.</summary>
    /// <returns>The running application or an expected platform or resource refusal.</returns>
    public static Result<BrowserApplication, Exception> Start()
    {
        if (!BrowserInterop.IsAttached()) { return new(new PlatformException("Attach the SoloUI browser module before starting.")); }
        PrepareApplicationCulture();
        var platform = new BrowserPlatform();
        var app = Application.CreateProcessApplication(platform, ownsPlatform: true);
        var started = app.BeginHostedRun();
        if (!started.IsSuccess) { return new(started.Error); }
        platform.Application = app;
        BrowserInterop.Current = platform;
        return new(new BrowserApplication(platform, app));
    }

    /// <summary>Gets the browser's name for a culture in its own language after the SoloUI loader attaches.</summary>
    /// <param name="culture">The culture to name.</param>
    /// <returns>The native language name including applicable script and region qualifiers.</returns>
    public static string NativeName(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return BrowserInterop.CultureName(culture.Name, culture.Name);
    }

    /// <summary>Gets the browser's name for a culture in the current UI language after the SoloUI loader attaches.</summary>
    /// <param name="culture">The culture to name.</param>
    /// <returns>The localized language name including applicable script and region qualifiers.</returns>
    public static string DisplayName(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return BrowserInterop.CultureName(culture.Name, CultureInfo.CurrentUICulture.Name);
    }

    // Ordinary application code such as $"{index:00}" can otherwise initialize
    // the runtime's culture tables in the middle of the first input event.
    private static void PrepareApplicationCulture()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        _ = culture.NumberFormat.NumberDecimalSeparator;
        _ = culture.DateTimeFormat.ShortDatePattern;
        _ = culture.CompareInfo;
        BrowserInterop.CultureReady(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    /// <summary>Shows a window inside an existing browser element identified by its HTML id.</summary>
    /// <param name="window">The caller-owned window. Close it normally to unmount it.</param>
    /// <param name="elementId">The id of the element whose content box sets the window size.</param>
    /// <returns>Success or the reason the mount was refused.</returns>
    public Result<Exception> Mount(Window window, string elementId)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrEmpty(elementId);
        Application.ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_disposed || !Application.IsRunning, this);
        return _platform.Mount(window, elementId);
    }

    /// <summary>Opens a user-selected UTF-8 text document during a browser user action.</summary>
    /// <param name="owner">The live browser window that owns the request.</param>
    /// <param name="accept">Optional file extensions or MIME types offered by the browser picker.</param>
    /// <returns>The selected document, an <see cref="OperationCanceledException"/> or a <see cref="PlatformException"/>.</returns>
    public ValueTask<Result<BrowserTextDocument, Exception>> OpenTextDocumentAsync(Window owner, string? accept = null) =>
        DocumentSource(owner) is { } source
            ? BrowserServices.OpenTextDocumentAsync(source, accept ?? string.Empty)
            : new(new Result<BrowserTextDocument, Exception>(DocumentUnavailable()));

    /// <summary>Writes UTF-8 text to a user-selected file during a browser user action.</summary>
    /// <param name="owner">The live browser window that owns the request.</param>
    /// <param name="suggestedName">The suggested file name in the save picker.</param>
    /// <param name="text">The text to write.</param>
    /// <returns>
    /// Success when the browser confirms the write, an <see cref="OperationCanceledException"/> or a <see cref="PlatformException"/>.
    /// </returns>
    /// <remarks>Requires a browser with a writable file picker. An already submitted commit stays under browser control.</remarks>
    public ValueTask<Result<Exception>> SaveTextDocumentAsync(Window owner, string suggestedName, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(suggestedName);
        ArgumentNullException.ThrowIfNull(text);
        return DocumentSource(owner) is { } source
            ? BrowserServices.SaveTextDocumentAsync(source, suggestedName, text)
            : new(new Result<Exception>(DocumentUnavailable()));
    }

    private BrowserWindow? DocumentSource(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Application.ThrowIfNotOwningThread();
        return !_disposed && Application.IsRunning && !owner.IsModalBlocked &&
            owner.Host is { Surface: BrowserWindow { Disposed: false } source, Application: var application } &&
            ReferenceEquals(application, Application) ? source : null;
    }

    private static PlatformException DocumentUnavailable() => new("A text document request needs a live browser window.");

    /// <summary>Ends the application and retires every mounted surface.</summary>
    public void Dispose()
    {
        Application.ThrowIfNotOwningThread();
        if (_disposed) { return; }
        _disposed = true;
        RetireInspector();
        if (BrowserInterop.Current == _platform) { BrowserInterop.Current = null; }
        GC.SuppressFinalize(this);
        Application.EndHostedRun();
    }
}

/// <summary>A text document read from a file the user selected in the browser.</summary>
public sealed class BrowserTextDocument
{
    internal BrowserTextDocument(string name, string text)
    {
        Name = name;
        Text = text;
    }

    /// <summary>Gets the selected file name.</summary>
    public string Name { get; }

    /// <summary>Gets the document's UTF-8 text decoded as a string.</summary>
    public string Text { get; }
}
