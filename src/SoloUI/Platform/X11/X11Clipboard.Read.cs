namespace SoloUI.Platform.X11;

internal sealed partial class X11Clipboard
{
    private static async ValueTask<Result<string, ClipboardUnavailableException>> ReadWithCancellation(
        X11SelectionRead reader, CancellationToken cancellationToken)
    {
        try { return await reader.Completion.AsTask().WaitAsync(cancellationToken); }
        catch (OperationCanceledException)
        {
            reader.Dispose();
            throw;
        }
    }
}
