namespace SoloUI.Audio;

/// <summary>Plays one encoded or raw source at a time through the application mixer.</summary>
public sealed partial class AudioPlayer : IAsyncDisposable
{
    private readonly AudioService _service;
    private readonly CancellationTokenSource _retiring;
    private readonly CancellationToken _lifetime;
    private Task? _retirement;
    private readonly AudioCommandGate _commands = new();
    private AudioInputLease? _source;
    private volatile bool _disposed;
    private TimeSpan? _duration;
    private AudioPlayback _snapshot = new(AudioPlaybackState.Empty, TimeSpan.Zero, null, false, null);
    private CancellationTokenSource? _reading;
    private Task? _producer;
    private AudioReadBuffer? _buffer;
    private float _gain = 1;
    private int _publishing;
    private long _transportRevision;

    internal AudioPlayer(AudioService service)
    {
        _service = service;
        _retiring = CancellationTokenSource.CreateLinkedTokenSource(service.Lifetime);
        _lifetime = _retiring.Token;
    }
    internal AudioService Service => _service;
    internal long Item { get; private set; }

    /// <summary>Gets the current transport snapshot. Read on the application thread.</summary>
    public AudioPlayback Playback => _snapshot;

    /// <summary>Gets the current item's display metadata.</summary>
    public AudioMetadata? Metadata { get; private set; }

    /// <summary>Occurs on the application thread when the transport snapshot changes.</summary>
    public event EventHandler? PlaybackChanged;

    /// <summary>Gets or sets this player's gain from zero to one.</summary>
    public float Gain
    {
        get => _gain;
        set
        {
            _service.VerifyAccess();
            ObjectDisposedException.ThrowIf(_disposed, this);
            AudioService.ValidateGain(value);
            Volatile.Write(ref _gain, value);
            _service.WakeOutput();
            _remote?.Change(AudioRemoteCommand.Gain, value);
        }
    }

    /// <summary>Gets whether the current stream is waiting for network data.</summary>
    public bool IsBuffering => _snapshot.RemoteBuffering || _source?.Buffering == true;

    /// <summary>Streams an HTTP or HTTPS M4A resource containing mono or stereo AAC-LC.</summary>
    /// <remarks>Byte ranges allow random access. A server that ignores ranges requires sequential reads to the destination.</remarks>
    public ValueTask<Result<Exception>> LoadStreamingAsync(Uri address, AudioMetadata? metadata = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!address.IsAbsoluteUri || address.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("An absolute HTTP or HTTPS address is required.", nameof(address));
        }
        return LoadCoreAsync(new StreamingAudio(address, BufferingChanged), metadata, true, cancellationToken);
    }

    private void BufferingChanged() => _service.Post(() =>
    {
        if (!_disposed) { PlaybackChanged?.Invoke(this, EventArgs.Empty); }
    });

    /// <summary>Loads encoded audio. The caller keeps ownership unless leaveOpen is false.</summary>
    public ValueTask<Result<Exception>> LoadAsync(Stream stream, AudioMetadata? metadata = null, bool leaveOpen = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return LoadCoreAsync(stream, metadata, !leaveOpen, cancellationToken);
    }

    internal ValueTask<Result<Exception>> LoadRepeatingAsync(Stream stream, CancellationToken cancellationToken) =>
        LoadCoreAsync(stream, metadata: null, ownsInput: true, cancellationToken, repeat: true);

    /// <summary>Loads a raw frame source. The caller keeps ownership unless leaveOpen is false.</summary>
    public ValueTask<Result<Exception>> LoadPcmAsync(IPcmSource source, AudioMetadata? metadata = null, bool leaveOpen = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Format.Validate();
        return LoadCoreAsync(source, metadata, !leaveOpen, cancellationToken);
    }

    private async ValueTask<Result<Exception>> LoadCoreAsync(IAsyncDisposable input, AudioMetadata? metadata,
        bool ownsInput, CancellationToken token, bool repeat = false)
    {
        _service.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (metadata?.Artwork is { IsAbsoluteUri: false })
        {
            throw new ArgumentException("Artwork requires an absolute URL.", nameof(metadata));
        }
        using var operation = BeginCommand(token);
        if (!_service.ReserveInput(input))
        {
            return new(new ArgumentException("This audio input is already loaded or opening.", nameof(input)));
        }
        var next = new AudioInputLease(_service, input, ownsInput, repeat);
        _inputs.Add(next);
        bool committed = false;
        bool entered = false;
        try
        {
            await _commands.WaitAsync(operation.Token);
            entered = true;
            if (input is Stream) { await Task.Yield(); }
            operation.Token.ThrowIfCancellationRequested();
            if (await TryLoadRemoteAsync(next, metadata, operation.Token))
            {
                committed = true;
                return default;
            }
            await next.OpenAsync(operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            TimeSpan? duration = await AudioWork.RunAsync(() => next.ReadDurationAsync(operation.Token));
            operation.Token.ThrowIfCancellationRequested();
            try { await RetireSourceAsync(); }
            catch (Exception error) when (AudioWork.IsExpected(error))
            {
                Item++;
                ResetPlayback(TimeSpan.Zero, AudioPlaybackState.Empty);
                throw;
            }
            _lifetime.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            _source = next;
            committed = true;
            _duration = duration is { Ticks: >= 0 } ? duration : null;
            Metadata = metadata;
            Item++;
            ResetPlayback(TimeSpan.Zero, AudioPlaybackState.Ready);
            return default;
        }
        catch (Exception error)
        {
            if (!committed && !ReferenceEquals(_source, next))
            {
                try { await next.DisposeAsync(); }
                catch (Exception cleanup)
                {
                    if (AudioWork.IsExpected(error) && AudioWork.IsExpected(cleanup))
                    {
                        return new(AudioWork.CombineFailure(error, cleanup));
                    }
                    throw new AggregateException(error, cleanup);
                }
            }
            if (AudioWork.IsExpected(error)) { return new(error); }
            throw;
        }
        finally
        {
            if (!committed && !ReferenceEquals(_source, next)) { _inputs.Remove(next); }
            if (entered) { _commands.Release(); }
        }
    }

    /// <summary>Starts or resumes the current item.</summary>
    public ValueTask<Result<Exception>> PlayAsync(CancellationToken cancellationToken = default) =>
        PlayAsync(null, cancellationToken);

    internal async ValueTask<Result<Exception>> PlayAsync(Func<bool>? admits, CancellationToken cancellationToken = default)
    {
        _service.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = BeginCommand(cancellationToken, isPlay: true);
        bool entered = false;
        bool requestedOutput = false;
        try
        {
            await _commands.WaitAsync(operation.Token);
            entered = true;
            CheckAdmission(admits);
            operation.Token.ThrowIfCancellationRequested();
            if (_source is null) { return new(new NotSupportedException("Load an audio source first.")); }
            if (_remote is not null)
            {
                await ExecuteRemoteAsync(AudioRemoteCommand.Play, 0, operation.Token);
                return default;
            }
            long revision = _transportRevision;
            var playback = Control;
            var state = playback.State;
            if (state is AudioPlaybackState.Ended or AudioPlaybackState.Failed)
            {
                await SeekCoreAsync(state == AudioPlaybackState.Failed ? playback.Position : TimeSpan.Zero, operation.Token);
            }
            operation.Token.ThrowIfCancellationRequested();
            CheckAdmission(admits);
            _service.BeginOutputRequest();
            requestedOutput = true;
            var opening = await _service.StartOutputAsync(operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            CheckAdmission(admits);
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (revision != _transportRevision)
            {
                return new(new OperationCanceledException("The play request was superseded."));
            }
            var buffer = _buffer ?? StartReading(_source);
            try { await buffer.WaitUntilPrimedAsync(operation.Token); }
            catch (Exception error) when (AudioWork.IsExpected(error) && error is not OperationCanceledException)
            {
                Fail(error);
                Publish();
                throw;
            }
            operation.Token.ThrowIfCancellationRequested();
            CheckAdmission(admits);
            ObjectDisposedException.ThrowIf(_disposed, this);
            lock (_service.RouteGate)
            {
                if (revision != _transportRevision)
                {
                    return new(new OperationCanceledException("The play request was superseded."));
                }
                _service.VerifyOutputAdmission(opening);
                ActivatePlayback(buffer);
            }
            _service.WakeOutput();
            Publish();
            return default;
        }
        catch (Exception error) when (AudioWork.IsExpected(error)) { return new(error); }
        finally
        {
            if (requestedOutput) { _service.EndOutputRequest(); }
            if (entered) { _commands.Release(); }
        }
    }

    /// <summary>Pauses the source at its current position.</summary>
    public void Pause()
    {
        _service.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        CancelPendingPlays();
        if (_remote is { } remote)
        {
            remote.Change(AudioRemoteCommand.Pause, 0);
            return;
        }
        lock (_service.Gate)
        {
            _transportRevision++;
            if (!PausePlayback()) { return; }
        }
        _service.WakeOutput();
        Publish();
    }

    /// <summary>Seeks and returns the actual position at which playback will resume.</summary>
    public ValueTask<Result<TimeSpan, Exception>> SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) =>
        SeekAsync(position, null, cancellationToken);

    internal async ValueTask<Result<TimeSpan, Exception>> SeekAsync(TimeSpan position, Func<bool>? admits,
        CancellationToken cancellationToken = default)
    {
        _service.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(position, TimeSpan.Zero);
        using var operation = BeginCommand(cancellationToken);
        bool entered = false;
        try
        {
            await _commands.WaitAsync(operation.Token);
            entered = true;
            CheckAdmission(admits);
            if (_remote is not null)
            {
                var remote = await ExecuteRemoteAsync(AudioRemoteCommand.Seek, position.TotalSeconds, operation.Token);
                return new(remote.Landed ?? remote.Playback.Position);
            }
            return new(await SeekCoreAsync(position, operation.Token));
        }
        catch (Exception error) when (AudioWork.IsExpected(error)) { return new(error); }
        finally { if (entered) { _commands.Release(); } }
    }

    private async ValueTask<TimeSpan> SeekCoreAsync(TimeSpan position, CancellationToken token, bool stop = false)
    {
        if (_source is not { CanSeek: true } source) { throw new NotSupportedException("The current audio source cannot seek."); }
        token.ThrowIfCancellationRequested();
        bool resume;
        TaskCompletionSource? opening = null;
        lock (_service.RouteGate)
        {
            resume = !stop && Control.State == AudioPlaybackState.Playing;
            if (resume) { opening = _service.BeginOutputRequest(); }
        }
        bool reserveOutput = resume;
        long revision = _transportRevision;
        try
        {
            await StopReadingAsync();
            _lifetime.ThrowIfCancellationRequested();
            if (_duration is { } duration && position > duration) { position = duration; }
            using var seek = BeginCommand(CancellationToken.None);
            TimeSpan actual = await AudioWork.RunAsync(() => source.SeekAsync(position, seek.Token));
            _lifetime.ThrowIfCancellationRequested();
            if (actual < TimeSpan.Zero || _duration is { } length && actual > length)
            {
                throw new InvalidDataException("The audio source returned a position outside its timeline.");
            }
            AudioReadBuffer? prepared = null;
            var control = Control;
            if (resume && control.State == AudioPlaybackState.Failed)
            {
                throw control.Error ?? new AudioUnavailableException("Audio output failed during positioning.");
            }
            if (resume && revision == _transportRevision)
            {
                prepared = StartReading(source);
                await prepared.WaitUntilPrimedAsync(_lifetime);
                _lifetime.ThrowIfCancellationRequested();
            }
            FinishSeek(actual, revision, prepared, opening, resume, stop);
            return actual;
        }
        catch (Exception error) when (AudioWork.IsExpected(error))
        {
            Fail(error);
            Publish();
            throw;
        }
        finally
        {
            if (reserveOutput) { _service.EndOutputRequest(); }
        }
    }

    private static void CheckAdmission(Func<bool>? admits)
    {
        if (admits is not null && !admits()) { throw new OperationCanceledException("The audio command no longer owns this item."); }
    }
}
