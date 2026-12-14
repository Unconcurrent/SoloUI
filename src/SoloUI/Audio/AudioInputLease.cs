namespace SoloUI.Audio;

// A native decoder and the owner share admission. Revocation lets the last admitted operation settle.
internal sealed class AudioInputLease(AudioService service, IAsyncDisposable input, bool ownsInput, bool repeat) : IPcmSource
{
    private const int _workerSnapshotBytes = 1024 * 1024;
    private readonly Lock _admission = new();
    private IPcmSource? _source = input as IPcmSource;
    private Task? _operation;
    private bool _starting;
    private bool _revoked;
    private TaskCompletionSource<Task?>? _operationStarted;
    private AudioInputRetirement? _retirement;

    internal bool IsUnopened { get; private set; } = true;
    internal bool RevokeOperations()
    {
        lock (_admission)
        {
            _revoked = true;
            return _starting || _operation is { IsCompleted: false };
        }
    }
    private IPcmSource Source => _source ?? throw new InvalidOperationException("The audio input is not open.");
    public PcmFormat Format => Source.Format;
    public bool CanSeek => Source.CanSeek;
    internal bool UsesBackgroundPlayback => AudioDecoders.IsNativeCompressed(Source) ||
        !OperatingSystem.IsBrowser() && service.UsesPreparedOutput &&
        (input is IPcmSource { SupportsBackgroundReads: true } ||
            input.GetType() == typeof(FileStream) || input.GetType() == typeof(MemoryStream));
    internal bool ReadsReadyFramesInline => input is IPcmSource || !OperatingSystem.IsBrowser();
    internal bool Repeats => repeat;

    internal byte[]? CopyEncodedMemory()
    {
        // Large assets use incremental reads through the lease, without multiplying the stream's retained storage.
        if (input.GetType() != typeof(MemoryStream) || input is not MemoryStream stream) { return null; }
        return stream is { CanRead: true, Position: 0, Length: <= _workerSnapshotBytes } ? stream.ToArray() : null;
    }

    internal Uri? StreamAddress => (input as StreamingAudio)?.Address;
    internal bool Buffering => input is StreamingAudio { Waiting: true };

    internal ValueTask<IPcmSource> OpenAsync(CancellationToken token)
    {
        BeginOperation(token);
        IsUnopened = false;
        try
        {
            return Track(input switch
            {
                Stream stream => OpenDecoderAsync(stream, token),
                StreamingAudio audio => audio.OpenAsync(token),
                _ => new ValueTask<IPcmSource>(Source),
            });
        }
        finally { EndAdmission(); }
    }

    internal ValueTask<TimeSpan?> ReadDurationAsync(CancellationToken token)
    {
        BeginOperation(token);
        try { return Track(repeat ? new ValueTask<TimeSpan?>((TimeSpan?)null) : AudioDecoders.ReadDurationAsync(Source, token)); }
        finally { EndAdmission(); }
    }

    public ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
    {
        BeginOperation(cancellationToken);
        try
        {
            return Track(repeat ? ReadRepeatingAsync(Source, samples, cancellationToken) :
                AudioDecoders.ReadPlaybackAsync(Source, samples, cancellationToken));
        }
        finally { EndAdmission(); }
    }

    private static async ValueTask<int> ReadRepeatingAsync(IPcmSource source, Memory<float> samples, CancellationToken token)
    {
        int channels = source.Format.Channels;
        int written = 0;
        bool rewound = false;
        while (written < samples.Length)
        {
            int frames = await AudioDecoders.ReadPlaybackAsync(source, samples[written..], token).ConfigureAwait(false);
            if (frames != 0)
            {
                written += frames * channels;
                rewound = false;
                continue;
            }
            if (rewound) { throw new InvalidDataException("The looping audio stream contains no readable frames."); }
            await source.SeekAsync(TimeSpan.Zero, token).ConfigureAwait(false);
            rewound = true;
        }
        return written / channels;
    }

    public ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
    {
        BeginOperation(cancellationToken);
        try { return Track(Source.SeekAsync(position, cancellationToken)); }
        finally { EndAdmission(); }
    }

    private void BeginOperation(CancellationToken token)
    {
        lock (_admission)
        {
            token.ThrowIfCancellationRequested();
            if (_revoked) { throw new OperationCanceledException(token); }
            ObjectDisposedException.ThrowIf(_retirement is not null, this);
            _operation = null;
            _starting = true;
        }
    }

    private ValueTask<T> Track<T>(ValueTask<T> operation)
    {
        if (operation.IsCompletedSuccessfully) { return new(operation.Result); }
        var pending = operation.AsTask();
        _operation = pending;
        return new(pending);
    }

    private void EndAdmission()
    {
        lock (_admission)
        {
            _starting = false;
            _operationStarted?.SetResult(_operation);
            _operationStarted = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var retirement = Retire();
        await retirement.Completion;
        retirement.ThrowIfFailed();
    }

    internal AudioInputRetirement Retire()
    {
        AudioInputRetirement retirement;
        Task<Task?>? admitting;
        Task? operation;
        lock (_admission)
        {
            if (_retirement is { } pending) { return pending; }
            // Reentrant disposal during a source callback must observe the same retirement.
            _retirement = retirement = new AudioInputRetirement();
            operation = _starting ? null : _operation;
            admitting = _starting ? (_operationStarted ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task : null;
        }
        _ = FinishRetirementAsync(retirement, admitting, operation);
        return retirement;
    }

    // Audio-only exception: this tail only releases source resources and can outlive the dispatcher.
    private async ValueTask<IPcmSource> OpenDecoderAsync(Stream stream, CancellationToken token)
    {
        var decoder = await AudioDecoders.OpenAsync(stream, leaveOpen: true, token).ConfigureAwait(false);
        _source = decoder;
        if (repeat && !decoder.CanSeek) { throw new NotSupportedException("Looping requires seekable encoded audio."); }
        return decoder;
    }

    private async Task FinishRetirementAsync(AudioInputRetirement retirement, Task<Task?>? admitting, Task? operation)
    {
        if (admitting is not null) { operation = await admitting.ConfigureAwait(false); }
        if (operation is not null) { await operation.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }

        if (_source is { } decoder && !ReferenceEquals(decoder, input))
        {
            await DisposeResourceAsync(decoder, retirement).ConfigureAwait(false);
        }
        if (ownsInput) { await DisposeResourceAsync(input, retirement).ConfigureAwait(false); }
        service.ReleaseInput(input);
        retirement.Complete();
    }

    private static async ValueTask DisposeResourceAsync(IAsyncDisposable resource, AudioInputRetirement retirement)
    {
        try
        {
            // An asynchronous disposal may itself await after the dispatcher has stopped.
            var context = SynchronizationContext.Current;
            ValueTask result;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                result = resource.DisposeAsync();
            }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
            await result.ConfigureAwait(false);
        }
        catch (Exception error) { retirement.Record(error); }
    }
}
