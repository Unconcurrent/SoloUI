namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxServices
{
    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("The URL must be absolute.", nameof(url));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Result<Exception>(new OperationCanceledException(cancellationToken)));
        }

        if (_desktop is not { } desktop)
        {
            return new(new Result<Exception>(new PlatformException("Native services have not started.")));
        }

        var portal = PortalForRequest(desktop);
        if (!portal.IsSuccess)
        {
            return new(new Result<Exception>(portal.Error));
        }

        string token = PortalRequests.NewToken();
        var prepared = PortalOpenUri.Create(url, token);
        if (!prepared.IsSuccess)
        {
            return new(new Result<Exception>(prepared.Error));
        }

        using var message = prepared.Value;
        var queued = portal.Value.Queue(message, token, null);
        if (!queued.IsSuccess)
        {
            return new(new Result<Exception>(queued.Error));
        }

        LinuxUrlRequest? interaction = null;
        bool transferred = false;
        try
        {
            interaction = new LinuxUrlRequest(queued.Value, desktop.Wake, cancellationToken);
            _interactions.Add(interaction);
            transferred = true;
            return interaction.Completion;
        }
        finally
        {
            if (!transferred)
            {
                queued.Value.Cancel();
                interaction?.Dispose();
            }
        }
    }
}
