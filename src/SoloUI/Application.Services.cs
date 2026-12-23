using System.Diagnostics;
using SoloUI.Audio;
using SoloUI.Platform;

namespace SoloUI;

public sealed partial class Application
{
    private AudioService? _audio;
    private CancellationTokenSource? _audioCancellation;
    internal IAudioOutput? ActiveAudioOutput { get; set; }
    private bool HasPendingDispatch => Posts.HasPending || _audio?.HasPlaybackProgress == true;

    /// <summary>Gets the shared playback service for this application.</summary>
    public AudioService Audio => _audio ??= CreateAudio();

    internal bool RunAudioPlaybackProgress(in PostedWork work)
    {
        if (_ended || HasRunFailure) { return false; }
        Boundary.Run(work);
        return !_ended && !HasRunFailure;
    }

    private AudioService CreateAudio()
    {
        _audioCancellation = new CancellationTokenSource();
        return new AudioService(new ApplicationAudioHost(this), _audioCancellation.Token);
    }

    internal void CancelAudio()
    {
        if (_audioCancellation is not { } cancellation) { return; }
        _audioCancellation = null;
        var pending = cancellation.CancelAsync();
        if (pending.IsCompleted)
        {
            cancellation.Dispose();
            pending.GetAwaiter().GetResult();
            return;
        }
        _ = pending.ContinueWith(static (finished, state) =>
        {
            ((CancellationTokenSource?)state)?.Dispose();
            if (finished.IsFaulted) { Trace.TraceError("Audio shutdown cancellation failed: {0}", finished.Exception); }
        }, cancellation, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Gets this application's clipboard service.</summary>
    public Clipboard Clipboard { get; }

    /// <summary>Gets this application's desktop notification service.</summary>
    public DesktopNotifications Notifications { get; }

    /// <summary>Gets this application's desktop status item service.</summary>
    public DesktopStatusItems StatusItems { get; }

    /// <summary>Registers a private TrueType or OpenType face before the application starts.</summary>
    /// <param name="family">The family name to request in this application. Faces are matched by weight and style.</param>
    /// <param name="data">Font bytes. The application retains a copy for its own lifetime.</param>
    /// <exception cref="InvalidOperationException">The application has already started.</exception>
    /// <exception cref="ArgumentException">The family is blank or the font is invalid.</exception>
    public void RegisterFont(string family, ReadOnlySpan<byte> data)
    {
        VerifyConfigurationAccess();
        if (_started || _fonts is not null) throw new InvalidOperationException("Register fonts before starting the application.");
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        byte[] bytes = data.ToArray();
        try
        {
            var face = OneFont.FontFace.Load(bytes);
            _applicationFonts.Add((family, face, bytes));
        }
        catch (OneFont.FontFormatException error)
        {
            throw new ArgumentException("Invalid application font.", nameof(data), error);
        }
    }

    /// <summary>Gets the font catalogue of this application.</summary>
    public Text.FontCatalogue Fonts { get; }

    internal Text.FontRegistry ReadyFonts
    {
        get
        {
            VerifyRunningAccess();
            return FontResources;
        }
    }

    /// <summary>Gets the support reported by the running backend.</summary>
    public ApplicationCapabilities Capabilities => RunningServices.Capabilities;

    /// <summary>Asks the system to open an absolute URL with its registered handler.</summary>
    /// <param name="url">The absolute URL.</param>
    /// <returns>Whether the system accepted the request.</returns>
    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url) => OpenUrlAsync(url, CancellationToken.None);

    /// <summary>Asks the system to open an absolute URL, with cancellation before acceptance where supported.</summary>
    /// <param name="url">The absolute URL.</param>
    /// <param name="cancellationToken">Requests cancellation.</param>
    /// <returns>Whether the system accepted the request, or its expected failure or cancellation.</returns>
    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("The URL must be absolute.", nameof(url));
        }

        var services = RunningServices;
        if (cancellationToken.IsCancellationRequested)
        {
            return new ValueTask<Result<Exception>>(new Result<Exception>(new OperationCanceledException(cancellationToken)));
        }

        return services.OpenUrlAsync(url, cancellationToken);
    }

    internal IPlatformServices RunningServices
    {
        get
        {
            VerifyRunningAccess();
            return Platform.Services;
        }
    }

    private void VerifyRunningAccess()
    {
        ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsRunning || _ended || !_servicesReady)
        {
            throw new InvalidOperationException("Desktop services require a ready, running application.");
        }
    }

}

/// <summary>Support provided by the current desktop backend.</summary>
/// <param name="ClipboardText">Whether the backend supports a text clipboard.</param>
/// <param name="FileDialogs">Whether the backend supports native file dialogs.</param>
/// <param name="OpenUrl">Whether the backend can request opening a URL.</param>
/// <param name="InputMethods">Whether the backend supports native input methods.</param>
public readonly record struct ApplicationCapabilities(bool ClipboardText, bool FileDialogs, bool OpenUrl, bool InputMethods);

/// <summary>The text clipboard of a running application.</summary>
public sealed class Clipboard
{
    private readonly Application _application;

    internal Clipboard(Application application) => _application = application;

    /// <summary>Reads the clipboard, or returns the system's refusal.</summary>
    /// <returns>The current text. An empty string means there is no text.</returns>
    public ValueTask<Result<string, Exception>> GetTextAsync() => GetTextAsync(CancellationToken.None);

    /// <summary>Reads the clipboard with cancellation.</summary>
    /// <param name="cancellationToken">Requests cancellation of the read.</param>
    /// <returns>The text, the system's refusal, or cancellation.</returns>
    public ValueTask<Result<string, Exception>> GetTextAsync(CancellationToken cancellationToken)
    {
        var services = _application.RunningServices;
        if (cancellationToken.IsCancellationRequested)
        {
            return new ValueTask<Result<string, Exception>>(
                new Result<string, Exception>(new OperationCanceledException(cancellationToken)));
        }

        return services.GetClipboardTextAsync(cancellationToken);
    }

    /// <summary>Offers text to the system clipboard.</summary>
    /// <param name="text">The text to offer.</param>
    /// <returns>Whether the offer was accepted.</returns>
    public Result<ClipboardUnavailableException> SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _application.RunningServices.SetClipboardText(text);
    }

    internal ValueTask<Result<string, Exception>> GetTextAsync(Platform.IPlatformSurface? source, CancellationToken cancellationToken) =>
        _application.RunningServices.GetClipboardTextAsync(source, cancellationToken);

    internal ValueTask<Result<Exception>> SetTextAsync(string text, Platform.IPlatformSurface? source) =>
        _application.RunningServices.SetClipboardTextAsync(text, source);
}

/// <summary>The failure of a built-in operation that has no application handler to observe its result.</summary>
public sealed class ActionFailedEventArgs : EventArgs
{
    internal ActionFailedEventArgs(Control source, Exception error)
    {
        Source = source;
        Error = error;
    }

    /// <summary>Gets the control whose built-in action failed.</summary>
    public Control Source { get; }

    /// <summary>Gets the original typed failure.</summary>
    public Exception Error { get; }

    /// <summary>Set when the application has handled the outcome and no default dialog is needed.</summary>
    public bool Handled { get; set; }
}
