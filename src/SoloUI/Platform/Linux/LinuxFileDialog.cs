using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// Every stage runs on the owning UI thread. Completion schedules the caller's
// continuation; no native work runs from an asynchronous conversion callback.
[SupportedOSPlatform("linux")]
internal sealed class LinuxFileDialog : ILinuxPortalInteraction
{
    private readonly PortalRequests _requests;
    private readonly ILinuxPortalParent _parent;
    private readonly FileDialogOptions _options;
    private readonly bool _save;
    private readonly TaskCompletionSource<Result<IReadOnlyList<string>, Exception>> _open =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PortalOperation? _operation;
    private bool _started;

    internal LinuxFileDialog(PortalRequests requests, ILinuxWindow owner, ILinuxPortalParent parent,
        FileDialogOptions options, bool save)
    {
        _requests = requests;
        Owner = owner;
        _parent = parent;
        _options = options;
        _save = save;
    }

    internal ILinuxWindow Owner { get; }

    public bool Finished { get; private set; }

    public long Deadline => _started || Finished ? long.MaxValue : _parent.Deadline;

    internal ValueTask<Result<IReadOnlyList<string>, Exception>> OpenCompletion => new(_open.Task);

    internal async ValueTask<Result<string, Exception>> SaveCompletionAsync()
    {
        var result = await OpenCompletion.ConfigureAwait(false);
        return result.IsSuccess ? new(result.Value[0]) : new(result.Error);
    }

    public void Pump()
    {
        if (Finished)
        {
            return;
        }

        if (_options.CancellationToken.IsCancellationRequested)
        {
            _operation?.Cancel();
            if (_operation is null) { Finish(new(new OperationCanceledException(_options.CancellationToken))); return; }
        }

        if (!_started)
        {
            Start();
        }

        if (_operation is { } operation)
        {
            if (Owner.IsDisposed)
            {
                operation.Cancel();
            }

            var pending = operation.Completion;
            if (pending.IsCompletedSuccessfully)
            {
                _operation = null;
                ReadResponse(pending.Result);
            }
        }
    }

    private void Start()
    {
        if (Owner.IsDisposed)
        {
            Finish(new(new OperationCanceledException()));
            return;
        }

        _parent.CheckDeadline();
        if (!_parent.Ready)
        {
            return;
        }

        _started = true;
        if (_parent.Failure is { } failure)
        {
            Finish(new(failure));
            return;
        }

        string token = PortalRequests.NewToken();
        var created = PortalFileChooser.Create(_parent.Identifier, token, _options, _save);
        if (!created.IsSuccess)
        {
            Finish(new(created.Error));
            return;
        }

        using var prepared = created.Value;
        var queued = _requests.Queue(prepared, token, Owner);
        if (queued.IsSuccess)
        {
            _operation = queued.Value;
        }
        else
        {
            Finish(new(PublicFailure(queued.Error)));
        }
    }

    private void ReadResponse(Result<DbusMessage, Exception> response)
    {
        if (!response.IsSuccess)
        {
            Finish(new(PublicFailure(response.Error)));
            return;
        }

        using var message = response.Value;
        var files = PortalFileChooser.ReadFiles(message);
        Finish(files.IsSuccess && _save && files.Value.Count != 1
            ? new(new PlatformException("The save dialog did not return exactly one file.")) : files);
    }

    private void Finish(Result<IReadOnlyList<string>, Exception> result)
    {
        if (Finished)
        {
            return;
        }

        Finished = true;
        try
        {
            _parent.Dispose();
        }
        finally
        {
            _open.SetResult(result);
        }
    }

    public void Dispose() => End(new PlatformException("The native file-dialog service ended before completion."));

    public void End(PlatformException failure)
    {
        if (Finished)
        {
            return;
        }

        // Consume an already delivered response before ending the service. The
        // request manager owns the operation; this job owns its successful reply.
        if (_operation is { } operation)
        {
            var pending = operation.Completion;
            if (pending.IsCompletedSuccessfully)
            {
                _operation = null;
                ReadResponse(pending.Result);
                return;
            }

            operation.Cancel();
        }

        Finish(new(failure));
    }

    private static Exception PublicFailure(Exception error) => error is OperationCanceledException or PlatformException
        ? error : new PlatformException("The desktop portal file dialog failed.", error);
}
