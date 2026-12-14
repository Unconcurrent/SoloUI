using System.Diagnostics;
using System.Runtime.InteropServices;
using SoloUI.Audio;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxServices
{
    public IAudioOutputProvider AudioOutput => PulseAudioOutput.Provider.Instance;
}

internal sealed partial class PulseAudioOutput : IPreparedAudioOutput
{
    private const string _pulse = "libpulse.so.0";
    private const int _block = 480;
    private const uint _startCorked = 0x01;
    private static readonly TimeSpan _operationTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _timingInterval = TimeSpan.FromMilliseconds(20);
    private const int _bytesPerFrame = 8;
    private const int _requestedBufferFrames = _block * 8;
    private nint _loop;
    private nint _context;
    private nint _stream;
    private int _targetFrames;
    private uint _prebufferBytes;
    private uint _deviceIndex = uint.MaxValue;
    private long _submittedFrames;
    private long _consumedFrames;
    private long _lastTriggeredUnderflow = -1;
    private bool _startIssued;
    private bool _started;
    private nint _drain;
    private unsafe int* _drainCompletion;
    private long _drainFrames;
    private long _drainedFrames;
    private bool _drainUncertain;
    private nint _timing;
    private unsafe int* _timingCompletion;
    private long _timingStarted;
    private unsafe StreamEvents* _events;
    private int _observedSuspension;
    private bool _suspended;
    private bool _resumeNeedsRecovery;

    public PcmFormat Format => new(AudioReadBuffer.Rate, 2);
    public int BlockFrames => _block;
    public int PrerollFrames => _targetFrames;
    public long LastConfirmedFrames => _consumedFrames;

    internal sealed class Provider : IAudioOutputProvider
    {
        internal static Provider Instance { get; } = new();

        public bool UseBackgroundOutput => true;

        public ValueTask<IAudioOutput> OpenAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = new PulseAudioOutput();
            try
            {
                output.Connect(cancellationToken);
                return new(output);
            }
            catch
            {
                output.Dispose();
                throw;
            }
        }
    }

    private unsafe void Connect(CancellationToken token)
    {
        long started = Stopwatch.GetTimestamp();
        _loop = LoopNew();
        if (_loop == 0) { throw new AudioUnavailableException("PulseAudio cannot create a main loop."); }
        using var wake = RegisterWake(token);
        _context = ContextNew(LoopApi(_loop), "SoloUI");
        if (_context == 0 || ContextConnect(_context, 0, 1, 0) < 0)
        {
            throw new AudioUnavailableException("No PulseAudio or PipeWire Pulse server is available.");
        }
        while (ContextState(_context) != 4) { PumpUntil(started, "connect", token); }
        var format = new SampleSpec { Format = BitConverter.IsLittleEndian ? 5 : 6, Rate = AudioReadBuffer.Rate, Channels = 2 };
        _stream = StreamNew(_context, "Playback", ref format, 0);
        var attributes = new BufferAttributes
        {
            Maximum = uint.MaxValue,
            Target = _requestedBufferFrames * _bytesPerFrame,
            Prebuffer = uint.MaxValue,
            MinimumRequest = uint.MaxValue,
            Fragment = uint.MaxValue,
        };
        if (_stream == 0 || StreamConnect(_stream, 0, ref attributes, _startCorked, 0, 0) < 0)
        {
            throw new AudioUnavailableException("PulseAudio refused the playback stream.");
        }
        while (StreamState(_stream) != 2) { PumpUntil(started, "connect", token); }
        var configured = StreamBufferAttributes(_stream);
        if (configured is null || configured->Target < _block * _bytesPerFrame)
        {
            throw new AudioUnavailableException("PulseAudio configured a buffer smaller than one playback block.");
        }
        _targetFrames = (int)(configured->Target / _bytesPerFrame);
        _prebufferBytes = configured->Prebuffer;
        _deviceIndex = StreamDeviceIndex(_stream);
        _timingCompletion = (int*)NativeMemory.AllocZeroed((nuint)sizeof(int));
        _events = (StreamEvents*)NativeMemory.AllocZeroed((nuint)sizeof(StreamEvents));
        _events->UnderflowPosition = -1;
        StreamSetSuspendedCallback(_stream, &SuspensionChanged, _events);
        StreamSetUnderflowCallback(_stream, &PlaybackUnderflow, _events);
        StreamSetStartedCallback(_stream, &PlaybackStarted, _events);
        ReadSuspension();
    }

    private CancellationTokenRegistration RegisterWake(CancellationToken token) =>
        token.UnsafeRegister(static (output, _) =>
        {
            if (output is PulseAudioOutput owner) { LoopWakeup(owner._loop); }
        }, this);

    private void PumpUntil(long started, string operation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var remaining = _operationTimeout - Stopwatch.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
        {
            throw new AudioUnavailableException($"PulseAudio did not {operation} before the deadline.");
        }
        Pump((int)Math.Ceiling(remaining.TotalMicroseconds), token);
    }

    private void Pump(int timeoutMicroseconds, CancellationToken token)
    {
        if (LoopPrepare(_loop, timeoutMicroseconds) < 0)
        {
            throw new AudioUnavailableException("The PulseAudio connection was lost.");
        }
        // Prepare clears old wakes. Renew cancellation after Prepare so Poll cannot miss it.
        if (token.IsCancellationRequested) { LoopWakeup(_loop); }
        if (LoopPoll(_loop) < 0 || LoopDispatch(_loop) < 0 ||
            ContextState(_context) >= 5 || _stream != 0 && StreamState(_stream) >= 3)
        {
            throw new AudioUnavailableException("The PulseAudio connection was lost.");
        }
        token.ThrowIfCancellationRequested();
        if (_deviceIndex != uint.MaxValue && StreamDeviceIndex(_stream) != _deviceIndex)
        {
            throw new AudioUnavailableException("PulseAudio moved playback to another device.");
        }
        ReadSuspension();
    }

    [UnmanagedCallersOnly]
    private static unsafe void SuspensionChanged(nint stream, StreamEvents* events) => events->SuspensionVersion++;

    [UnmanagedCallersOnly]
    private static unsafe void PlaybackUnderflow(nint stream, StreamEvents* events) =>
        events->UnderflowPosition = StreamUnderflowIndex(stream);

    [UnmanagedCallersOnly]
    private static unsafe void PlaybackStarted(nint stream, StreamEvents* events) => events->UnderflowPosition = -1;

    private unsafe void ReadSuspension()
    {
        if (_events is null) { return; }
        int state = StreamIsSuspended(_stream);
        if (state < 0) { throw new AudioUnavailableException("PulseAudio cannot report playback suspension."); }
        bool suspended = state != 0;
        if (_observedSuspension != _events->SuspensionVersion || _suspended != suspended)
        {
            _observedSuspension = _events->SuspensionVersion;
            _suspended = suspended;
            // A suspended sink can discard queued samples. No clock or drain reply can prove them after resume.
            _resumeNeedsRecovery |= _startIssued && _submittedFrames > _consumedFrames;
            ReleaseTiming();
            _timingStarted = 0;
            if (_drain != 0) { _drainUncertain = true; }
        }
        if (!_suspended && _resumeNeedsRecovery)
        {
            throw new AudioUnavailableException("PulseAudio resumed after suspending unconfirmed playback.");
        }
    }

    public unsafe ValueTask StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_started) { return default; }
        using var wake = RegisterWake(cancellationToken);
        long started = Stopwatch.GetTimestamp();
        while (_suspended) { PumpUntil(started, "resume the playback device", cancellationToken); }
        int completion = 0;
        // The server can play as soon as it receives uncork, before the operation acknowledges.
        _startIssued = true;
        var operation = StreamCork(_stream, 0, &CompleteOperation, &completion);
        WaitForOperation(operation, &completion, started, "start playback", cancellationToken);
        if (_submittedFrames < (_prebufferBytes + (long)_bytesPerFrame - 1) / _bytesPerFrame)
        {
            completion = 0;
            operation = StreamTrigger(_stream, &CompleteOperation, &completion);
            WaitForOperation(operation, &completion, started, "start the short playback buffer", cancellationToken);
        }
        _started = true;
        return default;
    }

    public ValueTask<AudioOutputProgress> WaitAsync(int minimumWritableFrames, long consumedWatermark,
        CancellationToken cancellationToken) =>
        WaitForProgress(minimumWritableFrames, consumedWatermark, finalDrain: false, cancellationToken);

    public ValueTask<AudioOutputProgress> AcknowledgeAsync(long frame, CancellationToken cancellationToken) =>
        WaitForProgress(0, frame, finalDrain: true, cancellationToken, allowConfirmedProgress: true);

    public ValueTask<AudioOutputProgress> DrainAsync(long finalFrame, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(finalFrame, _submittedFrames);
        return WaitForProgress(0, finalFrame, finalDrain: true, cancellationToken);
    }

    private ValueTask<AudioOutputProgress> WaitForProgress(int minimumWritableFrames, long consumedWatermark, bool finalDrain,
        CancellationToken cancellationToken, bool allowConfirmedProgress = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumWritableFrames);
        ArgumentOutOfRangeException.ThrowIfNegative(consumedWatermark);
        cancellationToken.ThrowIfCancellationRequested();
        Pump(0, cancellationToken);
        if (ReadProgress() is { } ready) { return new(ready); }

        bool recoverPrebuffer = !finalDrain && minimumWritableFrames == 0 && consumedWatermark != long.MaxValue;
        using var wake = RegisterWake(cancellationToken);
        long? drainWaitStarted = finalDrain ? Stopwatch.GetTimestamp() : null;
        while (true)
        {
            if (finalDrain && _started && !_suspended && _drain == 0) { BeginDrain(); }
            if (recoverPrebuffer) { ResumePrebufferedPlayback(cancellationToken); }
            Pump(ProgressTimeout(drainWaitStarted), cancellationToken);
            if (ReadProgress() is { } progress) { return new(progress); }
        }

        AudioOutputProgress? ReadProgress()
        {
            ReadConsumedFrames(finalDrain);
            int writable = ReadWritableFrames();
            bool ready = finalDrain ? _drainedFrames >= consumedWatermark ||
                allowConfirmedProgress && _consumedFrames >= consumedWatermark :
                minimumWritableFrames == 0 && consumedWatermark == long.MaxValue ||
                minimumWritableFrames > 0 && writable >= minimumWritableFrames ||
                consumedWatermark != long.MaxValue && _consumedFrames >= consumedWatermark;
            return ready ? new(writable, _consumedFrames) : null;
        }
    }

    private unsafe void ResumePrebufferedPlayback(CancellationToken token)
    {
        if (!_started || _suspended || _events is null) { return; }
        // The adjusted playback clock can lead a parked native read position.
        long underflow = _events->UnderflowPosition;
        if (underflow <= _lastTriggeredUnderflow) { return; }
        long queuedBytes = _submittedFrames * _bytesPerFrame - underflow;
        if (queuedBytes <= 0 || queuedBytes >= _prebufferBytes) { return; }

        // Pulse rearms prebuffering after an underrun. The producer may need confirmation of these
        // queued frames before it can supply more, so a progress waiter must be able to resume them.
        int completion = 0;
        long started = Stopwatch.GetTimestamp();
        token.ThrowIfCancellationRequested();
        var operation = StreamTrigger(_stream, &CompleteOperation, &completion);
        if (operation != 0) { _lastTriggeredUnderflow = underflow; }
        WaitForOperation(operation, &completion, started, "resume prebuffered playback", token);
    }

    private int ProgressTimeout(long? drainWaitStarted)
    {
        if (_suspended || !_started) { return -1; }
        TimeSpan? remaining = null;
        if (_drain != 0 && drainWaitStarted is { } started)
        {
            // Only the current EOF waiter owns this deadline. The server may still be draining an older tail.
            remaining = _operationTimeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero) { throw new AudioUnavailableException("PulseAudio did not drain before the deadline."); }
        }
        if (_timing != 0 || _submittedFrames > _consumedFrames)
        {
            var interval = _timing != 0 ? _operationTimeout : _timingInterval;
            var timing = interval - Stopwatch.GetElapsedTime(_timingStarted);
            if (remaining is null || timing < remaining) { remaining = timing; }
        }
        return remaining is { } timeout ? (int)Math.Max(0, Math.Ceiling(timeout.TotalMicroseconds)) : -1;
    }

    private unsafe void BeginDrain()
    {
        // A wait can be canceled while the server still owns the drain. Keep one per stream until acknowledgement.
        _drainCompletion = (int*)NativeMemory.AllocZeroed((nuint)sizeof(int));
        _drainFrames = _submittedFrames;
        _drainUncertain = false;
        try { _drain = BeginOperation(StreamDrain(_stream, &CompleteOperation, _drainCompletion), "drain playback"); }
        catch { ReleaseDrain(); throw; }
    }

    private unsafe void ReleaseDrain()
    {
        if (_drainCompletion is null) { return; }
        EndOperation(_drain, *_drainCompletion);
        NativeMemory.Free(_drainCompletion);
        _drainCompletion = null;
        _drain = 0;
    }

    private unsafe void ObserveDrain(bool finalDrain)
    {
        if (_drainCompletion is null || *_drainCompletion == 0) { return; }
        bool succeeded = *_drainCompletion > 0;
        ReleaseDrain();
        if (_drainUncertain || _suspended) { return; }
        if (!succeeded)
        {
            if (finalDrain && _drainFrames == _submittedFrames)
            {
                throw new AudioUnavailableException("PulseAudio refused to drain playback.");
            }
            return;
        }
        _drainedFrames = Math.Max(_drainedFrames, _drainFrames);
        _consumedFrames = Math.Max(_consumedFrames, _drainedFrames);
    }

    private int ReadWritableFrames()
    {
        if (_started && _suspended) { return 0; }
        nuint bytes = StreamWritable(_stream);
        if (bytes == nuint.MaxValue) { throw new AudioUnavailableException("PulseAudio cannot report writable data."); }
        return (int)Math.Min((nuint)int.MaxValue, bytes / _bytesPerFrame);
    }

    private unsafe void ReadConsumedFrames(bool finalDrain)
    {
        ObserveDrain(finalDrain);
        if (!_started || _suspended || _submittedFrames == _consumedFrames) { return; }

        // Pulse's cached clock can go longer between updates than the source ring can hold.
        if (_timing != 0)
        {
            int status = *_timingCompletion;
            if (status == 0)
            {
                if (Stopwatch.GetElapsedTime(_timingStarted) >= _operationTimeout)
                {
                    throw new AudioUnavailableException("PulseAudio did not report playback progress before the deadline.");
                }
                return;
            }
            ReleaseTiming();
            if (status < 0) { throw new AudioUnavailableException("PulseAudio refused to report playback progress."); }
            var timing = StreamTimingInfo(_stream);
            if (timing is not null && timing->ReadIndexCorrupt == 0 && timing->ReadIndex >= 0)
            {
                // Keep sink-held PCM and exclude client transport extrapolation from the confirmation.
                ulong latency = timing->SinkMicroseconds;
                long sinkFrames = (long)(latency / 1_000_000) * AudioReadBuffer.Rate
                    + (long)((latency % 1_000_000 * AudioReadBuffer.Rate + 999_999) / 1_000_000);
                long played = timing->ReadIndex / _bytesPerFrame - sinkFrames;
                // Only native drain confirms the final submitted frame.
                _consumedFrames = Math.Clamp(played, _consumedFrames, _submittedFrames - 1);
            }
        }

        if (_timingStarted == 0 || Stopwatch.GetElapsedTime(_timingStarted) >= _timingInterval)
        {
            _timingStarted = Stopwatch.GetTimestamp();
            _timing = BeginOperation(StreamUpdateTiming(_stream, &CompleteOperation, _timingCompletion), "refresh playback timing");
        }
    }

    private unsafe void ReleaseTiming()
    {
        if (_timing == 0) { return; }
        EndOperation(_timing, *_timingCompletion);
        *_timingCompletion = 0;
        _timing = 0;
    }

    public unsafe ValueTask WriteAsync(ReadOnlyMemory<float> samples, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (samples.Length % Format.Channels != 0)
        {
            throw new ArgumentException("PulseAudio requires a whole number of playback frames.", nameof(samples));
        }
        if (samples.IsEmpty) { return default; }
        fixed (float* data = samples.Span)
        {
            // With no release callback, libpulse copies the memory during this call.
            if (StreamWrite(_stream, data, checked((nuint)samples.Length * sizeof(float)), 0, 0, 0) < 0)
            {
                throw new AudioUnavailableException("PulseAudio refused a playback block.");
            }
        }
        _submittedFrames += samples.Length / Format.Channels;
        return default;
    }

    [UnmanagedCallersOnly]
    private static unsafe void CompleteOperation(nint stream, int success, int* completion) =>
        *completion = success != 0 ? 1 : -1;

    private static nint BeginOperation(nint operation, string name) => operation != 0 ? operation :
        throw new AudioUnavailableException($"PulseAudio could not {name}.");

    private static void EndOperation(nint operation, int completion)
    {
        if (operation == 0) { return; }
        if (completion == 0) { OperationCancel(operation); }
        OperationUnref(operation);
    }

    private unsafe void WaitForOperation(nint operation, int* completion, long started, string name, CancellationToken token)
    {
        BeginOperation(operation, name);
        try
        {
            while (*completion == 0) { PumpUntil(started, name, token); }
            token.ThrowIfCancellationRequested();
            if (*completion < 0) { throw new AudioUnavailableException($"PulseAudio could not {name}."); }
        }
        finally { EndOperation(operation, *completion); }
    }

    public unsafe void Dispose()
    {
        ReleaseDrain();
        ReleaseTiming();
        if (_stream != 0)
        {
            if (_events is not null)
            {
                StreamSetSuspendedCallback(_stream, null, null);
                StreamSetUnderflowCallback(_stream, null, null);
                StreamSetStartedCallback(_stream, null, null);
            }
            _ = StreamDisconnect(_stream);
            StreamUnref(_stream);
            _stream = 0;
        }
        NativeMemory.Free(_events);
        NativeMemory.Free(_timingCompletion);
        _events = null;
        _timingCompletion = null;
        if (_context != 0)
        {
            ContextDisconnect(_context);
            ContextUnref(_context);
            _context = 0;
        }
        if (_loop != 0)
        {
            LoopFree(_loop);
            _loop = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SampleSpec
    {
        internal int Format;
        internal uint Rate;
        internal byte Channels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferAttributes
    {
        internal uint Maximum;
        internal uint Target;
        internal uint Prebuffer;
        internal uint MinimumRequest;
        internal uint Fragment;
    }

    private struct StreamEvents
    {
        internal long UnderflowPosition;
        internal int SuspensionVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimingInfo
    {
        internal CLong TimestampSeconds;
        internal CLong TimestampMicroseconds;
        internal int SynchronizedClocks;
        internal ulong SinkMicroseconds;
        internal ulong SourceMicroseconds;
        internal ulong TransportMicroseconds;
        internal int Playing;
        internal int WriteIndexCorrupt;
        internal long WriteIndex;
        internal int ReadIndexCorrupt;
        internal long ReadIndex;
    }

    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_new")]
    private static partial nint LoopNew();
    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_get_api")]
    private static partial nint LoopApi(nint loop);
    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_prepare")]
    private static partial int LoopPrepare(nint loop, int timeout);
    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_poll")]
    private static partial int LoopPoll(nint loop);
    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_dispatch")]
    private static partial int LoopDispatch(nint loop);
    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_wakeup")]
    private static partial void LoopWakeup(nint loop);
    [LibraryImport(_pulse, EntryPoint = "pa_mainloop_free")]
    private static partial void LoopFree(nint loop);
    [LibraryImport(_pulse, EntryPoint = "pa_context_new", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ContextNew(nint api, string name);
    [LibraryImport(_pulse, EntryPoint = "pa_context_connect")]
    private static partial int ContextConnect(nint context, nint server, int flags, nint spawn);
    [LibraryImport(_pulse, EntryPoint = "pa_context_get_state")]
    private static partial int ContextState(nint context);
    [LibraryImport(_pulse, EntryPoint = "pa_context_disconnect")]
    private static partial void ContextDisconnect(nint context);
    [LibraryImport(_pulse, EntryPoint = "pa_context_unref")]
    private static partial void ContextUnref(nint context);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_new", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint StreamNew(nint context, string name, ref SampleSpec format, nint map);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_connect_playback")]
    private static partial int StreamConnect(nint stream, nint device, ref BufferAttributes attributes, uint flags,
        nint volume, nint syncStream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_get_state")]
    private static partial int StreamState(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_get_device_index")]
    private static partial uint StreamDeviceIndex(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_get_buffer_attr")]
    private static unsafe partial BufferAttributes* StreamBufferAttributes(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_writable_size")]
    private static partial nuint StreamWritable(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_get_timing_info")]
    private static unsafe partial TimingInfo* StreamTimingInfo(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_get_underflow_index")]
    private static partial long StreamUnderflowIndex(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_update_timing_info")]
    private static unsafe partial nint StreamUpdateTiming(nint stream, delegate* unmanaged<nint, int, int*, void> callback,
        int* completion);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_is_suspended")]
    private static partial int StreamIsSuspended(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_set_suspended_callback")]
    private static unsafe partial void StreamSetSuspendedCallback(nint stream,
        delegate* unmanaged<nint, StreamEvents*, void> callback, StreamEvents* events);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_set_underflow_callback")]
    private static unsafe partial void StreamSetUnderflowCallback(nint stream,
        delegate* unmanaged<nint, StreamEvents*, void> callback, StreamEvents* events);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_set_started_callback")]
    private static unsafe partial void StreamSetStartedCallback(nint stream,
        delegate* unmanaged<nint, StreamEvents*, void> callback, StreamEvents* events);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_cork")]
    private static unsafe partial nint StreamCork(nint stream, int cork, delegate* unmanaged<nint, int, int*, void> callback,
        int* completion);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_trigger")]
    private static unsafe partial nint StreamTrigger(nint stream, delegate* unmanaged<nint, int, int*, void> callback,
        int* completion);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_drain")]
    private static unsafe partial nint StreamDrain(nint stream, delegate* unmanaged<nint, int, int*, void> callback,
        int* completion);
    [LibraryImport(_pulse, EntryPoint = "pa_operation_cancel")]
    private static partial void OperationCancel(nint operation);
    [LibraryImport(_pulse, EntryPoint = "pa_operation_unref")]
    private static partial void OperationUnref(nint operation);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_write")]
    private static unsafe partial int StreamWrite(nint stream, float* samples, nuint bytes, nint release, long offset, int flags);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_disconnect")]
    private static partial int StreamDisconnect(nint stream);
    [LibraryImport(_pulse, EntryPoint = "pa_stream_unref")]
    private static partial void StreamUnref(nint stream);
}
