namespace SoloUI.Audio;

public sealed partial class AudioPlayer
{
    /// <summary>Stops playback promptly. A pending initial read can defer the rewind or source cleanup.</summary>
    public ValueTask<Result<Exception>> StopAsync(CancellationToken cancellationToken = default) =>
        StopAsync(null, cancellationToken);

    internal ValueTask<Result<Exception>> StopAsync(Func<bool>? admits, CancellationToken cancellationToken = default)
    {
        _service.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var stopped = new TaskCompletionSource<Result<Exception>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = RunStopAsync(stopped, admits, cancellationToken);
        if (!command.IsCompletedSuccessfully)
        {
            _ = command.ContinueWith(failed =>
            {
                if (failed.Exception is not { } failure) { return; }
                var error = failure.GetBaseException();
                if (!stopped.TrySetException(error))
                {
                    _service.Post(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error));
                }
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        return new(stopped.Task);
    }

    private async Task RunStopAsync(TaskCompletionSource<Result<Exception>> stopped, Func<bool>? admits,
        CancellationToken cancellationToken)
    {
        using var operation = BeginCommand(cancellationToken);
        bool entered = false;
        bool acknowledged = false;
        try
        {
            CheckAdmission(admits);
            operation.Token.ThrowIfCancellationRequested();
            Pause();
            await _commands.WaitAsync(operation.Token);
            entered = true;
            CheckAdmission(admits);
            operation.Token.ThrowIfCancellationRequested();
            if (_source is not null)
            {
                if (_remote is not null)
                {
                    await ExecuteRemoteAsync(AudioRemoteCommand.Stop, 0, operation.Token);
                }
                else
                {
                    // A revoked Play has no audible state to drain. Keep the command gate for its ordered cleanup.
                    acknowledged = _buffer is { IsActive: false } && _producer is { IsCompleted: false };
                    if (acknowledged) { stopped.TrySetResult(default); }
                    await StopSourceAsync(acknowledged ? _lifetime : operation.Token);
                }
            }
            stopped.TrySetResult(default);
        }
        catch (Exception error) when (AudioWork.IsExpected(error))
        {
            if (!acknowledged) { stopped.TrySetResult(new(error)); }
            else if (!_disposed) { Fail(error, allowEmpty: true); }
        }
        finally { if (entered) { _commands.Release(); } }
    }

    private async ValueTask StopSourceAsync(CancellationToken token)
    {
        if (_source?.CanSeek == true)
        {
            _ = await SeekCoreAsync(TimeSpan.Zero, token, stop: true);
        }
        else
        {
            try { await RetireSourceAsync(); }
            finally
            {
                Item++;
                ResetPlayback(TimeSpan.Zero, AudioPlaybackState.Empty);
            }
        }
    }
}
