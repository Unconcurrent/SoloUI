using System.Runtime.Versioning;
using SoloUI.Text;

namespace SoloUI.Platform.Browser;

internal enum BrowserClipboardCommand { Copy, Cut, Paste }

[SupportedOSPlatform("browser")]
internal sealed class BrowserServices : IPlatformServices
{
    private (BrowserClipboardCommand Command, string? Text)? _clipboardEvent;

    public ApplicationCapabilities Capabilities => new(ClipboardText: true, FileDialogs: false, OpenUrl: true, InputMethods: true);
    public IAudioOutputProvider? AudioOutput => BrowserAudio.Output;
    public IMediaSessionProvider? MediaSession => BrowserAudio.Media;

    internal static unsafe Result<Exception> PresentPdf(Window owner, string name, byte[] pdf, bool download)
    {
        if (owner.Host is { Surface: BrowserWindow { Disposed: false } source } && !owner.IsModalBlocked)
        {
            fixed (byte* bytes = pdf)
            {
                if (BrowserInterop.PresentPdf(source.Id, name, download, (nint)bytes, pdf.Length)) { return default; }
            }
        }
        return new(new PlatformException(download ? "The browser refused the PDF download." : "The browser refused the PDF preview."));
    }

    internal ValueTask<Result<bool, Exception>> InvokeClipboardEvent(Control target, BrowserClipboardCommand command, string? text)
    {
        _clipboardEvent = (command, text);
        try
        {
            var operation = command switch
            {
                BrowserClipboardCommand.Copy => target.GetCapability<ICopyTarget>()?.CopyAsync(),
                BrowserClipboardCommand.Cut => target.GetCapability<IEditTarget>()?.CutAsync(),
                _ => target.GetCapability<IEditTarget>()?.PasteAsync(),
            };
            return operation ?? new(new Result<bool, Exception>(false));
        }
        finally { _clipboardEvent = null; }
    }

    public ValueTask<Result<string, Exception>> GetClipboardTextAsync(CancellationToken cancellationToken = default) =>
        GetClipboardTextAsync(null, cancellationToken);

    public async ValueTask<Result<string, Exception>> GetClipboardTextAsync(IPlatformSurface? source, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
        if (_clipboardEvent is { Command: BrowserClipboardCommand.Paste } clipboardEvent)
        {
            _clipboardEvent = null;
            return clipboardEvent.Text is { } text ? new(text) : new(Unavailable());
        }

        try
        {
            var answer = await RequestClipboard(source, string.Empty, write: false).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
            return ClipboardFailure(answer.Status) is { } failure ? new(failure) : new(answer.Text);
        }
        catch (OperationCanceledException failure) { return new(failure); }
    }

    public Result<ClipboardUnavailableException> SetClipboardText(string text)
    {
        if (_clipboardEvent is not { Command: BrowserClipboardCommand.Copy or BrowserClipboardCommand.Cut })
        {
            return new(Unavailable());
        }
        _clipboardEvent = null;
        return BrowserInterop.OfferClipboardEvent(text) ? default : new(Unavailable());
    }

    public async ValueTask<Result<Exception>> SetClipboardTextAsync(string text, IPlatformSurface? source)
    {
        if (_clipboardEvent is { Command: BrowserClipboardCommand.Copy or BrowserClipboardCommand.Cut })
        {
            var offer = SetClipboardText(text);
            return offer.IsSuccess ? default : new(offer.Error);
        }

        var answer = await RequestClipboard(source, text, write: true).ConfigureAwait(false);
        return ClipboardFailure(answer.Status) is { } failure ? new(failure) : default;
    }

    private static Task<(int Status, string Text)> RequestClipboard(IPlatformSurface? source, string text, bool write)
    {
        var completion = new TaskCompletionSource<(int Status, string Text)>(TaskCreationOptions.RunContinuationsAsynchronously);
        BrowserInterop.ClipboardRequest((source as BrowserSurface)?.Id ?? 0, text, write,
            (status, value) => completion.SetResult((status, value)));
        return completion.Task;
    }

    private static Exception? ClipboardFailure(int status) => status switch
    {
        0 => null,
        2 => new OperationCanceledException(),
        _ => Unavailable(),
    };

    private static ClipboardUnavailableException Unavailable() => new("The browser refused the text clipboard operation.");

    public ValueTask<Result<IReadOnlyList<string>, Exception>> ShowOpenFileDialogAsync(IPlatformWindow owner, FileDialogOptions options) =>
        new(new Result<IReadOnlyList<string>, Exception>(new PlatformException("The browser does not supply absolute file paths.")));

    public ValueTask<Result<string, Exception>> ShowSaveFileDialogAsync(IPlatformWindow owner, FileDialogOptions options) =>
        new(new Result<string, Exception>(new PlatformException("The browser does not supply absolute file paths.")));

    internal static async ValueTask<Result<BrowserTextDocument, Exception>> OpenTextDocumentAsync(BrowserWindow source, string accept)
    {
        var result = await RequestDocument(source, false, accept, string.Empty).ConfigureAwait(false);
        return DocumentFailure(source, result.Status, "open") is { } failure
            ? new(failure) : new(new BrowserTextDocument(result.Name, result.Text));
    }

    internal static async ValueTask<Result<Exception>> SaveTextDocumentAsync(BrowserWindow source, string name, string text)
    {
        var result = await RequestDocument(source, true, name, text).ConfigureAwait(false);
        return DocumentFailure(source, result.Status, "save") is { } failure ? new(failure) : default;
    }

    private static Task<(int Status, string Name, string Text)> RequestDocument(
        BrowserWindow source, bool save, string name, string text)
    {
        var completion = new TaskCompletionSource<(int Status, string Name, string Text)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        BrowserInterop.DocumentRequest(source.Id, save, name, text,
            (status, selectedName, content) => completion.SetResult((status, selectedName, content)));
        return completion.Task;
    }

    private static Exception? DocumentFailure(BrowserWindow source, int status, string operation) => status switch
    {
        2 => new OperationCanceledException(),
        0 when source.Disposed => new OperationCanceledException(),
        0 => null,
        3 => new PlatformException("This browser does not offer a writable file picker."),
        _ => new PlatformException($"The browser could not {operation} the text document."),
    };

    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Result<Exception>(new OperationCanceledException(cancellationToken)));
        }
        if ((url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp) && BrowserInterop.OpenUrl(url.AbsoluteUri))
        {
            return default;
        }
        return new(new Result<Exception>(new PlatformException("The browser refused to open the URL.")));
    }

    public FontFallbackCandidates GetFallbackFaces(FontQuery query) => new([]);
    public IReadOnlyList<SystemFontFace> GetFamilyFaces(string family) => [];
}
