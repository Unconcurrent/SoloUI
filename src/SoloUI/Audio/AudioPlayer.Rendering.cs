namespace SoloUI.Audio;

public sealed partial class AudioPlayer
{
    private PlaybackControl _control = new(AudioPlaybackState.Empty, TimeSpan.Zero, null, null);
    private PlaybackControl Control => Volatile.Read(ref _control);
    internal long TimelineRevision { get; private set; }
    internal bool IsRetired => _disposed;
    internal float RenderGain => Volatile.Read(ref _gain);

    internal RenderLane? ActiveRenderLane
    {
        get
        {
            var control = Control;
            return !_disposed && control.State == AudioPlaybackState.Playing ? control.Lane : null;
        }
    }

    private AudioReadBuffer StartReading(AudioInputLease source)
    {
        int frames = _service.PlaybackBlockFrames;
        bool background = source.UsesBackgroundPlayback;
        var buffer = new AudioReadBuffer(background ? _service.PlaybackPrerollFrames : 0, background,
            _service.UsesPreparedOutput ? _service.OutputSignal.SupplyChanged : null);
        var reading = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        lock (_service.Gate)
        {
            _buffer = buffer;
            _reading = reading;
        }
        var token = reading.Token;
        var producer = background
            ? AudioCodecWork.RunPlaybackAsync(() => buffer.FillAsync(source, 0, token))
            : buffer.FillAsync(source, source.ReadsReadyFramesInline ? frames : 0, token);
        lock (_service.Gate)
        {
            if (ReferenceEquals(_buffer, buffer)) { _producer = producer; }
        }
        return buffer;
    }

    private async ValueTask StopReadingAsync()
    {
        var (reading, producer, buffer) = DetachReader();
        try { await ReleaseReaderAsync(reading, buffer, producer); }
        finally { if (producer is not null) { await producer; } }
    }

    private (CancellationTokenSource? Reading, Task? Producer, AudioReadBuffer? Buffer) DetachReader()
    {
        (CancellationTokenSource? Reading, Task? Producer, AudioReadBuffer? Buffer) detached;
        lock (_service.Gate)
        {
            var current = Control;
            while (current.Lane is not null && !ReplaceControl(ref current, current with { Origin = current.Position, Lane = null })) { }
            detached = (_reading, _producer, _buffer);
            detached.Buffer?.Retire();
            _reading = null;
            _producer = null;
            _buffer = null;
        }
        _service.WakeOutput();
        return detached;
    }

    private bool ReplaceControl(ref PlaybackControl previous, PlaybackControl next)
    {
        var found = Interlocked.CompareExchange(ref _control, next, previous);
        if (ReferenceEquals(found, previous)) { return true; }
        previous = found;
        return false;
    }

    private void ActivatePlayback(AudioReadBuffer buffer)
    {
        var current = Control;
        var lane = current.Lane ?? new RenderLane(buffer, _producer);
        buffer.Activate();
        while (!ReplaceControl(ref current, current with { State = AudioPlaybackState.Playing, Lane = lane })) { }
    }

    private bool PausePlayback()
    {
        var current = Control;
        while (current.State == AudioPlaybackState.Playing)
        {
            if (ReplaceControl(ref current, current with { State = AudioPlaybackState.Paused })) { return true; }
        }
        return false;
    }

    internal bool Owns(RenderLane lane) => !_disposed && ReferenceEquals(Control.Lane, lane);

    internal void ConfirmRender(long confirmed)
    {
        var control = Control;
        if (_disposed || control.Lane is not { } lane) { return; }
        long played = lane.PublishPosition();
        bool finished = lane.Draining && confirmed >= lane.MixedThrough &&
            control.State == AudioPlaybackState.Playing &&
            ReplaceControl(ref control, control with
            {
                State = lane.Error is null ? AudioPlaybackState.Ended : AudioPlaybackState.Failed,
                Error = lane.Error,
            });
        if (finished) { lane.Draining = false; }
        if (finished || played - lane.LastPublished >= AudioReadBuffer.Rate / 30)
        {
            lane.LastPublished = played;
            QueueProgress();
        }
    }

    internal void RewindOutput()
    {
        var control = Control;
        if (control.State is AudioPlaybackState.Playing or AudioPlaybackState.Paused)
        {
            control.Lane?.Rewind();
        }
    }

    internal void FailOutput(Exception error)
    {
        var control = Control;
        while (control.State is AudioPlaybackState.Playing or AudioPlaybackState.Paused)
        {
            if (!ReplaceControl(ref control, control with { State = AudioPlaybackState.Failed, Error = error })) { continue; }
            QueueProgress();
            return;
        }
    }

    private void QueueProgress()
    {
        Volatile.Write(ref _publishing, 1);
        _service.SchedulePlaybackProgress();
    }

    internal bool HasRenderProgress => Volatile.Read(ref _publishing) != 0;

    internal void PublishRenderProgress()
    {
        if (Interlocked.Exchange(ref _publishing, 0) != 0) { Publish(); }
    }

    internal void Fail(Exception error, bool allowEmpty = false)
    {
        var current = Control;
        while (allowEmpty || current.State != AudioPlaybackState.Empty)
        {
            if (!ReplaceControl(ref current, current with { State = AudioPlaybackState.Failed, Error = error })) { continue; }
            _service.WakeOutput();
            QueueProgress();
            return;
        }
    }

    private void ResetPlayback(TimeSpan position, AudioPlaybackState state)
    {
        Volatile.Write(ref _control, new PlaybackControl(state, position, null, null));
        _service.WakeOutput();
        Publish();
    }

    private void FinishSeek(TimeSpan position, long revision, AudioReadBuffer? prepared, TaskCompletionSource? opening,
        bool resume, bool stop)
    {
        lock (_service.RouteGate)
        {
            var control = Control;
            if (resume && control.State == AudioPlaybackState.Failed)
            {
                throw control.Error ?? new AudioUnavailableException("Audio output failed during positioning.");
            }
            resume &= revision == _transportRevision;
            RenderLane? lane = null;
            if (resume && prepared is not null)
            {
                _service.VerifyOutputAdmission(opening);
                prepared.Activate();
                lane = new RenderLane(prepared, _producer);
            }
            var state = stop ? AudioPlaybackState.Ready : resume ? AudioPlaybackState.Playing : AudioPlaybackState.Paused;
            Volatile.Write(ref _control, new PlaybackControl(state, position, lane, null));
            TimelineRevision++;
        }
        _service.WakeOutput();
        Publish();
    }

    private void Publish()
    {
        if (_disposed) { return; }
        var control = Control;
        var position = control.Position;
        if (_duration is { } duration && position > duration) { position = duration; }
        PublishPlayback(new AudioPlayback(control.State, position, _duration, _source?.CanSeek == true, control.Error));
    }

    private sealed record PlaybackControl(AudioPlaybackState State, TimeSpan Origin, RenderLane? Lane, Exception? Error)
    {
        internal TimeSpan Position
        {
            get
            {
                double seconds = Origin.TotalSeconds + (double)(Lane?.Confirmed ?? 0) / AudioReadBuffer.Rate;
                return seconds >= TimeSpan.MaxValue.TotalSeconds ? TimeSpan.MaxValue : TimeSpan.FromSeconds(seconds);
            }
        }
    }

    private void PublishPlayback(AudioPlayback next)
    {
        if (_disposed || next.State == _snapshot.State && next.Position == _snapshot.Position && next.Error == _snapshot.Error &&
            next.RemoteBuffering == _snapshot.RemoteBuffering && next.Duration == _snapshot.Duration &&
            next.CanSeek == _snapshot.CanSeek && _publishedItem == Item &&
            _publishedTimelineRevision == TimelineRevision) { return; }
        _snapshot = next;
        _publishedItem = Item;
        _publishedTimelineRevision = TimelineRevision;
        _service.UpdateMedia(this);
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    private long _publishedItem;
    private long _publishedTimelineRevision;

    private async ValueTask RetireSourceAsync()
    {
        try { await StopReadingAsync(); }
        finally
        {
            var source = _source;
            ClearSource();
            if (source is not null)
            {
                try { await source.DisposeAsync(); }
                finally { _inputs.Remove(source); }
            }
        }
    }

    private void ClearSource()
    {
        _source = null;
        _duration = null;
        Metadata = null;
    }

    /// <summary>Retires the player and waits for cleanup of its current and pending owned inputs.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) { return _retirement is { } pending ? new(pending) : default; }
        _service.VerifyAccess();
        var retirement = StartRetirement();
        if (_snapshot.State != AudioPlaybackState.Empty)
        {
            _snapshot = new(AudioPlaybackState.Empty, TimeSpan.Zero, null, false, null);
            Metadata = null;
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
        return new(retirement);
    }
}
