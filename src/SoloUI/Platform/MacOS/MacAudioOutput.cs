using System.Diagnostics;
using System.Runtime.InteropServices;
using SoloUI.Audio;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacServices
{
    public IAudioOutputProvider AudioOutput => MacAudioOutput.Provider.Instance;
}

internal sealed partial class MacAudioOutput : IPreparedAudioOutput
{
    private const string _audioToolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    private const int _blockFrames = 480;
    private const int _channels = 2;
    private const int _frameBytes = _channels * sizeof(float);
    private const int _blockBytes = _blockFrames * _frameBytes;
    private const int _invalidRunState = -66678;
    private const uint _sampleTimeValid = 1;
    private static readonly TimeSpan _progressLimit = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _clockCheck = TimeSpan.FromMilliseconds(8);
    private readonly Slot[] _slots = new Slot[3];
    private TaskCompletionSource? _ready;
    private bool _closed;
    private nint _queue;
    private nint _timeline;
    private GCHandle _self;
    private bool _started;
    private long _submitted;
    private long _consumed;

    public PcmFormat Format => new(AudioReadBuffer.Rate, _channels);
    public int BlockFrames => _blockFrames;
    public int PrerollFrames => _slots.Length * BlockFrames;
    public long LastConfirmedFrames => _consumed;

    internal sealed class Provider : IAudioOutputProvider
    {
        internal static Provider Instance { get; } = new();

        public bool UseBackgroundOutput => true;

        public ValueTask<IAudioOutput> OpenAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = new MacAudioOutput();
            output.Open();
            return new(output);
        }
    }

    private unsafe void Open()
    {
        var format = new AudioDescription
        {
            SampleRate = AudioReadBuffer.Rate,
            FormatId = 0x6c70636d,
            FormatFlags = 9,
            BytesPerPacket = _frameBytes,
            FramesPerPacket = 1,
            BytesPerFrame = _frameBytes,
            ChannelsPerFrame = _channels,
            BitsPerChannel = 32,
        };
        _self = GCHandle.Alloc(this);
        try
        {
            Check(QueueNew(ref format, &BufferReturned, GCHandle.ToIntPtr(_self), 0, 0, 0, out _queue), "Open Core Audio Output");
            Check(QueueCreateTimeline(_queue, out _timeline), "Create the Core Audio playback timeline");
            for (int i = 0; i < _slots.Length; i++)
            {
                Check(QueueAllocate(_queue, _blockBytes, out nint handle), "Allocate a Core Audio buffer");
                _slots[i].Handle = handle;
            }
        }
        catch
        {
            Close();
            throw;
        }
    }

    [UnmanagedCallersOnly]
    private static void BufferReturned(nint user, nint queue, nint buffer)
    {
        if (GCHandle.FromIntPtr(user).Target is not MacAudioOutput output ||
            Volatile.Read(ref output._closed) || Volatile.Read(ref output._queue) != queue) { return; }
        for (int i = 0; i < output._slots.Length; i++)
        {
            if (output._slots[i].Handle != buffer) { continue; }
            if (Interlocked.Exchange(ref output._slots[i].Busy, 0) != 0)
            {
                Interlocked.Exchange(ref output._ready, null)?.TrySetResult();
            }
            return;
        }
    }

    public ValueTask StartAsync(CancellationToken cancellationToken)
    {
        CheckAccess(cancellationToken);
        if (_started) { return default; }
        if (_submitted == 0) { throw new AudioUnavailableException("Core Audio needs prepared PCM before it can start."); }
        Check(QueueStart(_queue, 0), "Start Core Audio");
        _started = true;
        return default;
    }

    public async ValueTask<AudioOutputProgress> WaitAsync(int minimumWritableFrames, long consumedWatermark,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumWritableFrames);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minimumWritableFrames, PrerollFrames);
        ArgumentOutOfRangeException.ThrowIfNegative(consumedWatermark);
        var progress = ReadProgress(cancellationToken);
        long changed = Stopwatch.GetTimestamp();
        while (!IsReady(progress, minimumWritableFrames, consumedWatermark))
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _ready, ready);
            try
            {
                // A native buffer can return between sampling capacity and publishing the waiter.
                progress = UpdateProgress(progress, ref changed, cancellationToken);
                if (IsReady(progress, minimumWritableFrames, consumedWatermark)) { break; }
                var remaining = _progressLimit - Stopwatch.GetElapsedTime(changed);
                if (remaining <= TimeSpan.Zero)
                {
                    throw new AudioUnavailableException("Core Audio stopped advancing playback.");
                }

                // A returned slot can precede playback. Check the clock during a consumption wait.
                var delay = _started && consumedWatermark != long.MaxValue && remaining > _clockCheck
                    ? _clockCheck : remaining;
                try { await ready.Task.WaitAsync(delay, cancellationToken); }
                catch (TimeoutException) { }
                progress = UpdateProgress(progress, ref changed, cancellationToken);
            }
            finally
            {
                Interlocked.CompareExchange(ref _ready, null, ready);
            }
        }
        return progress;
    }

    private static bool IsReady(AudioOutputProgress progress, int minimumWritableFrames, long consumedWatermark) =>
        minimumWritableFrames == 0 && consumedWatermark == long.MaxValue ||
        minimumWritableFrames != 0 && progress.WritableFrames >= minimumWritableFrames ||
        consumedWatermark != long.MaxValue && progress.ConsumedFrames >= consumedWatermark;

    private AudioOutputProgress UpdateProgress(AudioOutputProgress prior, ref long changed, CancellationToken cancellationToken)
    {
        var current = ReadProgress(cancellationToken);
        if (current != prior) { changed = Stopwatch.GetTimestamp(); }
        return current;
    }

    private AudioOutputProgress ReadProgress(CancellationToken cancellationToken)
    {
        CheckAccess(cancellationToken);
        if (_started) { _ = ReadPlaybackClock(); }
        int writable = 0;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (Volatile.Read(ref _slots[i].Busy) == 0) { writable += BlockFrames; }
        }
        return new(writable, _consumed);
    }

    private double ReadPlaybackClock()
    {
        int status = QueueGetCurrentTime(_queue, _timeline, out var time, out byte discontinuity);
        if (status == _invalidRunState) { return _consumed; }
        Check(status, "Read the Core Audio playback timeline");
        if (discontinuity != 0)
        {
            throw new AudioUnavailableException("The Core Audio playback timeline changed.");
        }
        if ((time.Flags & _sampleTimeValid) == 0 || !double.IsFinite(time.SampleTime)) { return _consumed; }
        long consumed = (long)Math.Clamp(time.SampleTime, 0, _submitted);
        _consumed = Math.Max(_consumed, consumed);
        return time.SampleTime;
    }

    private void CheckAccess(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _closed), this);
    }

    public unsafe ValueTask WriteAsync(ReadOnlyMemory<float> samples, CancellationToken cancellationToken)
    {
        CheckAccess(cancellationToken);
        if (samples.IsEmpty || samples.Length % _channels != 0 || samples.Length > _blockFrames * _channels)
        {
            throw new ArgumentException("Supply complete stereo frames within one Core Audio block.", nameof(samples));
        }
        // The clock advances through an underrun. A new route must establish a fresh sample origin.
        if (_started && ReadPlaybackClock() >= _submitted)
        {
            throw new AudioUnavailableException("The Core Audio playback queue ran out of prepared samples.");
        }
        for (int i = 0; i < _slots.Length; i++)
        {
            ref var slot = ref _slots[i];
            if (Volatile.Read(ref slot.Busy) != 0) { continue; }
            var buffer = (AudioQueueBuffer*)slot.Handle;
            samples.Span.CopyTo(new Span<float>((void*)buffer->Data, samples.Length));
            buffer->DataSize = (uint)samples.Length * sizeof(float);
            Volatile.Write(ref slot.Busy, 1);
            int status = QueueEnqueue(_queue, slot.Handle, 0, 0);
            if (status != 0) { Volatile.Write(ref slot.Busy, 0); }
            Check(status, "Submit a Core Audio buffer");
            _submitted += samples.Length / _channels;
            return default;
        }
        throw new AudioUnavailableException("No Core Audio playback slot is writable.");
    }

    public void Dispose() => Close();

    private void Close()
    {
        Volatile.Write(ref _closed, true);
        Interlocked.Exchange(ref _ready, null)?.TrySetResult();
        int timelineStatus = 0;
        if (_timeline != 0)
        {
            timelineStatus = QueueDisposeTimeline(_queue, _timeline);
            if (timelineStatus == 0) { _timeline = 0; }
        }
        if (_queue != 0)
        {
            Check(QueueDispose(_queue, 1), "Close Core Audio");
            _queue = 0;
            _timeline = 0;
        }
        if (_self.IsAllocated) { _self.Free(); }
        Check(timelineStatus, "Close the Core Audio playback timeline");
    }

    private static void Check(int status, string description)
    {
        if (status != 0) { throw new AudioUnavailableException($"{description} failed ({status})."); }
    }

    private struct Slot
    {
        internal nint Handle;
        internal int Busy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioDescription
    {
        internal double SampleRate;
        internal uint FormatId;
        internal uint FormatFlags;
        internal uint BytesPerPacket;
        internal uint FramesPerPacket;
        internal uint BytesPerFrame;
        internal uint ChannelsPerFrame;
        internal uint BitsPerChannel;
        internal uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioQueueBuffer
    {
        internal uint Capacity;
        internal nint Data;
        internal uint DataSize;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct AudioTimeStamp
    {
        [FieldOffset(0)] internal double SampleTime;
        [FieldOffset(56)] internal uint Flags;
    }

    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueNewOutput")]
    private static unsafe partial int QueueNew(ref AudioDescription format, delegate* unmanaged<nint, nint, nint, void> callback,
        nint userData, nint callbackRunLoop, nint callbackRunLoopMode, uint flags, out nint queue);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueAllocateBuffer")]
    private static partial int QueueAllocate(nint queue, uint bytes, out nint buffer);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueEnqueueBuffer")]
    private static partial int QueueEnqueue(nint queue, nint buffer, uint packetCount, nint packets);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueStart")]
    private static partial int QueueStart(nint queue, nint startTime);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueCreateTimeline")]
    private static partial int QueueCreateTimeline(nint queue, out nint timeline);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueGetCurrentTime")]
    private static partial int QueueGetCurrentTime(nint queue, nint timeline, out AudioTimeStamp time, out byte discontinuity);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueDisposeTimeline")]
    private static partial int QueueDisposeTimeline(nint queue, nint timeline);
    [LibraryImport(_audioToolbox, EntryPoint = "AudioQueueDispose")]
    private static partial int QueueDispose(nint queue, byte immediate);
}
