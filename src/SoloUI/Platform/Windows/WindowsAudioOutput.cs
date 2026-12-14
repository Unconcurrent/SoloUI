using System.Diagnostics;
using System.Runtime.InteropServices;
using SoloUI.Audio;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsServices
{
    public IAudioOutputProvider AudioOutput => field ??= new WindowsAudioOutput.Provider();
}

internal sealed partial class WindowsAudioOutput : IPreparedAudioOutput
{
    private const uint _sharedEventStream = 0x88040000;
    private const int _blockFrames = 480;
    private nint _client;
    private nint _render;
    private uint _capacity;
    private nint _enumerator;
    private nint _notification;
    private string? _endpoint;
    private CancellationTokenRegistration _cancelWake;
    private CancellationTokenRegistration _waitWake;
    private CancellationToken _waitToken;
    private long _submitted;
    private long _consumed;
    private bool _apartment;
    private bool _started;

    private nint EventHandle => NotificationEvent(_notification);

    public PcmFormat Format => new(AudioReadBuffer.Rate, 2);
    public int BlockFrames => _blockFrames;
    public int PrerollFrames => checked((int)_capacity);
    public long LastConfirmedFrames => _consumed;

    internal sealed class Provider : IAudioOutputProvider
    {
        public bool UseBackgroundOutput => true;

        public ValueTask<IAudioOutput> OpenAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var output = new WindowsAudioOutput();
            output.Open(cancellationToken);
            return new(output);
        }
    }

    private void Open(CancellationToken cancellationToken)
    {
        // This worker uses native waits and has no STA message queue.
        Check(CoInitializeEx(0, 0), "Initialize COM for the Windows audio owner");
        _apartment = true;
        try { Configure(cancellationToken); }
        catch
        {
            Close();
            throw;
        }
    }

    private unsafe void Configure(CancellationToken cancellationToken)
    {
        nint device = 0;
        try
        {
            Check(WindowsCom.CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1,
                new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), out _enumerator), "Find the Windows audio endpoint");
            RegisterNotifications();
            device = DefaultEndpoint();
            _endpoint = EndpointId(device);
            Guid clientInterface = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
            nint client = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)WindowsCom.Method(device, 3))
                (device, &clientInterface, 1, 0, &client), "Activate WASAPI");
            _client = client;
            var wave = new WaveFormat
            {
                Tag = 3,
                Channels = 2,
                SamplesPerSecond = AudioReadBuffer.Rate,
                BytesPerSecond = AudioReadBuffer.Rate * 8,
                BlockAlignment = 8,
                BitsPerSample = 32,
            };
            Check(((delegate* unmanaged[Stdcall]<nint, int, uint, long, long, WaveFormat*, Guid*, int>)WindowsCom.Method(client, 3))
                (client, 0, _sharedEventStream, 300_000, 0, &wave, null), "Initialize WASAPI playback");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(client, 13))
                (client, EventHandle), "Set the WASAPI buffer event");
            uint frames = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)WindowsCom.Method(client, 4))(client, &frames), "Read WASAPI capacity");
            if (frames < _blockFrames) { throw new AudioUnavailableException("The WASAPI buffer is smaller than one playback block."); }
            _capacity = frames;
            Guid renderInterface = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
            nint render = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)WindowsCom.Method(client, 14))
                (client, &renderInterface, &render), "Get the WASAPI render client");
            _render = render;
            _cancelWake = cancellationToken.UnsafeRegister(static state => ((WindowsAudioOutput?)state)?.Signal(), this);
        }
        finally
        {
            WindowsCom.Release(device);
        }
    }

    private unsafe nint DefaultEndpoint()
    {
        nint device = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)WindowsCom.Method(_enumerator, 4))
            (_enumerator, _renderFlow, _multimediaRole, &device), "Get the default multimedia endpoint");
        return device;
    }

    private static unsafe string EndpointId(nint device)
    {
        nint id = 0;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(device, 5))
                (device, &id), "Read the multimedia endpoint identity");
            return Marshal.PtrToStringUni(id) ?? throw new AudioUnavailableException("The audio endpoint has no identity.");
        }
        finally { Marshal.FreeCoTaskMem(id); }
    }

    private void CheckDefaultEndpoint()
    {
        if (!TakeEndpointChange()) { return; }
        var device = DefaultEndpoint();
        try
        {
            if (!string.Equals(_endpoint, EndpointId(device), StringComparison.Ordinal))
            {
                throw new AudioUnavailableException("The default Windows audio endpoint changed.");
            }
        }
        finally { WindowsCom.Release(device); }
    }

    private void Signal() => _ = SetEvent(EventHandle);

    public ValueTask<AudioOutputProgress> WaitAsync(int minimumWritableFrames, long consumedWatermark,
        CancellationToken cancellationToken)
    {
        RenewWaitCancellation(cancellationToken);
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CheckDefaultEndpoint();
            int padding = Padding();
            int writable = (int)_capacity - padding;
            if (_started) { _consumed = Math.Clamp(_submitted - padding, _consumed, _submitted); }
            if (minimumWritableFrames > 0 && writable >= minimumWritableFrames || _consumed >= consumedWatermark ||
                minimumWritableFrames == 0 && consumedWatermark == long.MaxValue)
            {
                return new(new AudioOutputProgress(writable, _consumed));
            }
            if (Stopwatch.GetElapsedTime(started) >= TimeSpan.FromSeconds(1))
            {
                throw new AudioUnavailableException("The Windows audio endpoint stopped consuming playback.");
            }
            if (WaitForSingleObject(EventHandle, 250) == uint.MaxValue)
            {
                throw new AudioUnavailableException("Waiting on the WASAPI buffer event failed.");
            }
        }
    }

    private void RenewWaitCancellation(CancellationToken cancellationToken)
    {
        if (_waitToken == cancellationToken) { return; }
        // The owner waits for the old SetEvent callback before releasing its event.
        _waitWake.Dispose();
        _waitToken = cancellationToken;
        _waitWake = cancellationToken.UnsafeRegister(static state => ((WindowsAudioOutput?)state)?.Signal(), this);
    }

    private unsafe int Padding()
    {
        uint frames = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)WindowsCom.Method(_client, 6))(_client, &frames), "Read WASAPI padding");
        return (int)frames;
    }

    public unsafe ValueTask WriteAsync(ReadOnlyMemory<float> samples, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckDefaultEndpoint();
        uint frames = (uint)(samples.Length / Format.Channels);
        var target = new Span<float>(GetBuffer(frames), samples.Length);
        samples.Span.CopyTo(target);
        ReleaseBuffer(frames, 0);
        _submitted += frames;
        return default;
    }

    public unsafe ValueTask StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckDefaultEndpoint();
        Check(((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(_client, 10))(_client), "Start WASAPI");
        _started = true;
        return default;
    }

    private unsafe byte* GetBuffer(uint frames)
    {
        byte* bytes = null;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, byte**, int>)WindowsCom.Method(_render, 3))
            (_render, frames, &bytes), "Acquire the WASAPI render buffer");
        return bytes;
    }

    private unsafe void ReleaseBuffer(uint frames, uint flags) =>
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)WindowsCom.Method(_render, 4))
            (_render, frames, flags), "Submit the WASAPI render buffer");

    private static void Check(int result, string operation)
    {
        if (result < 0) { throw new AudioUnavailableException(operation, WindowsCom.Error(operation, result)); }
    }

    public void Dispose() => Close();

    internal unsafe void Close()
    {
        _waitWake.Dispose();
        _cancelWake.Dispose();
        WindowsCom.Release(_render);
        _render = 0;
        if (_client != 0)
        {
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(_client, 11))(_client);
            WindowsCom.Release(_client);
            _client = 0;
        }
        CloseEndpointWatcher();
        if (_apartment)
        {
            _apartment = false;
            CoUninitialize();
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateEventW", SetLastError = true)]
    private static partial nint CreateEvent(nint attributes, int manualReset, int initialState, nint name);
    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint mode);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(nint handle, uint timeout);

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        internal ushort Tag;
        internal ushort Channels;
        internal uint SamplesPerSecond;
        internal uint BytesPerSecond;
        internal ushort BlockAlignment;
        internal ushort BitsPerSample;
        internal ushort ExtraBytes;
    }
}
