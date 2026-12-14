namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxServices
{
    public IMimeClipboard? MimeClipboard => _desktop?.MimeClipboard;

    public ValueTask<Result<string, Exception>> GetClipboardTextAsync(CancellationToken cancellationToken = default) =>
        ReadClipboardTextAsync(null, cancellationToken);

    public ValueTask<Result<string, Exception>> GetClipboardTextAfterDialogAsync(
        IPlatformSurface owner, CancellationToken cancellationToken) => ReadClipboardTextAsync(owner, cancellationToken);

    private async ValueTask<Result<string, Exception>> ReadClipboardTextAsync(
        IPlatformSurface? dialogOwner, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new OperationCanceledException(cancellationToken));
        }

        if (_desktop is not { } desktop)
        {
            return new(ClipboardUnavailable());
        }

        try
        {
            var result = dialogOwner is null
                ? await desktop.ReadClipboard(cancellationToken)
                : await desktop.ReadClipboardAfterDialog(dialogOwner, cancellationToken);
            return result.IsSuccess ? new(result.Value) : new(result.Error);
        }
        catch (OperationCanceledException cancelled)
        {
            return new(cancelled);
        }
    }

    public Result<ClipboardUnavailableException> SetClipboardText(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(text);
        return _desktop is { } desktop ? desktop.SetClipboardText(text) : new(ClipboardUnavailable());
    }

    private static ClipboardUnavailableException ClipboardUnavailable() =>
        new("Clipboard access requires an active Linux desktop.");
}
