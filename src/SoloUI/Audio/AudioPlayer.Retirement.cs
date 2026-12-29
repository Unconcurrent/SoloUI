namespace SoloUI.Audio;

public sealed partial class AudioPlayer
{
    private readonly List<AudioInputLease> _inputs = [];
    private readonly List<AudioCommandRequest> _activeCommands = [];
    private AudioInputLease[]? _shutdownInputs;
    private CleanupFailures _retirementFailures;
    private AudioInputRetirement[] _inputRetirements = [];
    private Task? _readerRelease;
    private Task? _settledProducer;
    private Task? _cancelRetirement;
    private Task? _cancelCommands;
    private Task? _remoteRetirement;

    internal void PrepareShutdown()
    {
        // Lifetime cancellation can resume a queued load inline and remove it before End reaches the player.
        if (!_disposed) { _shutdownInputs = _inputs.ToArray(); }
    }

    internal void RetireAtShutdown(ref CleanupFailures failures)
    {
        _ = StartRetirement();
        failures.Add(_retirementFailures);
        failures.AddSettled(_cancelCommands);
        failures.AddSettled(_cancelRetirement);
        failures.AddSettled(_readerRelease);
        failures.AddSettled(_settledProducer);
        failures.AddSettled(_remoteRetirement);
        AudioInputRetirement.CollectOrdered(_inputRetirements, ref failures);
        // Observe the combined public retirement fault as well as the individual steps above.
        _ = _retirement?.Exception;
    }

    private Task StartRetirement()
    {
        if (_retirement is { } pending) { return pending; }
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _retirement = complete.Task;
        _disposed = true;

        var inputs = _shutdownInputs ?? _inputs.ToArray();
        _shutdownInputs = null;
        _inputs.Clear();
        _retirementFailures.Capture(this, static player => player._service.RetireMedia(player));
        var (reading, producer, buffer) = DetachReader();
        bool outstanding = false;
        foreach (var input in inputs) { outstanding |= input.RevokeOperations(); }
        if (outstanding)
        {
            lock (_service.Gate) { _cancelCommands = Task.WhenAll(_activeCommands.Select(static command => command.Cancel())); }
            _cancelRetirement = _retiring.CancelAsync();
        }
        else
        {
            _retirementFailures.Capture(_retiring, static lifetime => lifetime.Cancel());
        }
        _readerRelease = ReleaseReaderAsync(reading, buffer, producer, _cancelRetirement);
        if (_remote is { } remote)
        {
            _remote = null;
            _remoteRetirement = remote.DisposeAsync().AsTask();
        }
        _settledProducer = buffer?.HasNativeProducer == true || producer is { IsCompleted: true } ? producer : null;
        ClearSource();

        var retirements = new AudioInputRetirement[inputs.Length];
        int index = 0;
        // Unopened transfers are owed immediately even while an admitted operation is still pending.
        foreach (var input in inputs)
        {
            if (input.IsUnopened) { retirements[index++] = input.Retire(); }
        }
        foreach (var input in inputs)
        {
            if (!input.IsUnopened) { retirements[index++] = input.Retire(); }
        }
        _inputRetirements = retirements;
        _ = FinishRetirementAsync(complete);
        return complete.Task;
    }

    // Audio-only exception: retirement observes resources and releases reservations without dispatcher work.
    private async Task FinishRetirementAsync(TaskCompletionSource complete)
    {
        var failures = _retirementFailures;
        if (_cancelCommands is { } commands)
        {
            await commands.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failures.AddSettled(commands);
        }
        if (_cancelRetirement is { } cancel)
        {
            await cancel.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failures.AddSettled(cancel);
        }
        if (_readerRelease is { } release)
        {
            await release.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failures.AddSettled(release);
        }
        failures.AddSettled(_settledProducer);
        if (_remoteRetirement is { } remote)
        {
            await remote.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failures.AddSettled(remote);
        }
        foreach (var retirement in _inputRetirements)
        {
            await retirement.Completion.ConfigureAwait(ConfigureAwaitOptions.None);
        }
        AudioInputRetirement.CollectOrdered(_inputRetirements, ref failures);
        _retiring.Dispose();
        _service.Remove(this);
        failures.Settle(complete);
    }

    private static async Task ReleaseReaderAsync(CancellationTokenSource? reading, AudioReadBuffer? buffer, Task? producer,
        Task? cancellation = null)
    {
        try
        {
            if (reading is not null) { await reading.CancelAsync().ConfigureAwait(false); }
        }
        finally
        {
            if (buffer?.HasNativeProducer == true && producer is not null)
            {
                await producer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            // Disposing a linked source blocks while its parent runs a supplier's cancellation callback.
            if (cancellation is not null) { await cancellation.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
            reading?.Dispose();
        }
    }

    private AudioCommandRequest BeginCommand(CancellationToken token, bool isPlay = false)
    {
        var command = new AudioCommandRequest(this, CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime), isPlay);
        lock (_service.Gate) { _activeCommands.Add(command); }
        return command;
    }

    private void CancelPendingPlays()
    {
        lock (_service.Gate)
        {
            foreach (var command in _activeCommands)
            {
                if (command.IsPlay) { _ = command.Cancel(); }
            }
        }
    }

    private sealed class AudioCommandRequest(AudioPlayer owner, CancellationTokenSource source, bool isPlay) : IDisposable
    {
        private Task? _cancellation;
        internal CancellationToken Token => source.Token;
        internal bool IsPlay => isPlay;
        internal Task Cancel() => _cancellation ??= source.CancelAsync();

        public void Dispose()
        {
            Task? pending;
            lock (owner._service.Gate)
            {
                owner._activeCommands.Remove(this);
                pending = _cancellation;
            }
            if (pending is null || pending.IsCompleted) { source.Dispose(); }
            else
            {
                _ = pending.ContinueWith(static (_, state) => ((CancellationTokenSource?)state)?.Dispose(),
                    source, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }
}
