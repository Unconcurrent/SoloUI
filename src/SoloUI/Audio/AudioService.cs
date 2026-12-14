using SoloUI.Platform;

namespace SoloUI.Audio;

/// <summary>Plays sound effects and streamed audio for a running application.</summary>
public sealed partial class AudioService
{
    private const int _voiceLimit = 32;
    private const int _playerLimit = 4;
    private readonly IAudioServiceHost _host;
    private readonly AudioVoice?[] _voices = new AudioVoice?[_voiceLimit];
    private readonly AudioPlayer?[] _players = new AudioPlayer?[_playerLimit];
    private readonly HashSet<object> _inputs = new(ReferenceEqualityComparer.Instance);
    private TaskCompletionSource? _opening;
    private TaskCompletionSource? _outputDemand;
    private TaskCompletionSource? _outputRetired;
    private Task? _backgroundOutput;
    private OutputGeometry? _outputGeometry;
    private int _pendingOutputRequests;
    private bool _ended;
    private float _gain = 1;

    internal AudioService(IAudioServiceHost host, CancellationToken lifetime)
    {
        _host = host;
        Lifetime = lifetime;
    }
    internal object Gate { get; } = new();
    internal object RouteGate { get; } = new();
    internal AudioOutputSignal OutputSignal { get; } = new();
    internal CancellationToken Lifetime { get; }
    internal int PlaybackBlockFrames => Volatile.Read(ref _outputGeometry)?.BlockFrames ?? 0;
    internal bool UsesPreparedOutput => Volatile.Read(ref _outputGeometry)?.Prepared == true;
    internal int PlaybackPrerollFrames => Volatile.Read(ref _outputGeometry)?.PrerollFrames ?? 0;
    internal void VerifyAccess() => _host.VerifyAccess();
    internal void VerifyOwnerThread() => _host.VerifyOwnerThread();
    internal IAudioRemotePlayer? CreateRemotePlayer(Action<AudioRemoteSnapshot> changed) =>
        (_host.Output as IAudioRemotePlayers)?.CreateRemotePlayer(changed);

    /// <summary>Gets whether the running provider implements PCM output.</summary>
    public bool SupportsOutput => _host.Output is not null;

    /// <summary>Gets whether the running provider implements system media sessions.</summary>
    public bool SupportsMediaSession => _host.Media is not null;

    /// <summary>Gets or sets overall playback gain between zero and one.</summary>
    public float Gain
    {
        get => _gain;
        set
        {
            VerifyAccess();
            ValidateGain(value);
            Volatile.Write(ref _gain, value);
            WakeOutput();
            if (_host.Output is IIndependentAudioClips independent) { independent.SetGain(value); }
        }
    }

    internal static void ValidateGain(float gain)
    {
        if (!float.IsFinite(gain) || gain is < 0 or > 1) { throw new ArgumentOutOfRangeException(nameof(gain)); }
    }

    /// <summary>Creates a player for encoded assets or an application-supplied PCM source.</summary>
    public Result<AudioPlayer, Exception> CreatePlayer()
    {
        VerifyAccess();
        lock (Gate)
        {
            int slot = Array.IndexOf(_players, null);
            if (slot == -1) { return new(new AudioUnavailableException("The player capacity is in use.")); }
            var player = new AudioPlayer(this);
            Volatile.Write(ref _players[slot], player);
            return new(player);
        }
    }

    /// <summary>Admits a short sound at the specified gain and returns independent stop and completion controls.</summary>
    public async ValueTask<Result<AudioVoice, Exception>> PlayAsync(SoundClip clip, float gain = 1,
        CancellationToken cancellationToken = default)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(clip);
        ValidateGain(gain);
        if (_host.Output is IIndependentAudioClips independent &&
            await independent.TryPlayClipAsync(this, clip, gain, cancellationToken) is { } workerClip)
        {
            return workerClip;
        }
        BeginOutputRequest();
        try
        {
            var opening = await StartOutputAsync(cancellationToken);
            AudioVoice voice;
            lock (RouteGate)
            {
                Lifetime.ThrowIfCancellationRequested();
                cancellationToken.ThrowIfCancellationRequested();
                VerifyOutputAdmission(opening);
                int slot = Array.IndexOf(_voices, null);
                if (slot == -1)
                {
                    return new(new AudioUnavailableException("The sound voice capacity is in use."));
                }
                voice = new AudioVoice(this, clip, gain) { OutputSlot = slot };
                Volatile.Write(ref _voices[slot], voice);
            }
            WakeOutput();
            return new(voice);
        }
        catch (Exception error) when (AudioWork.IsExpected(error)) { return new(error); }
        finally { EndOutputRequest(); }
    }

    internal TaskCompletionSource? BeginOutputRequest()
    {
        lock (RouteGate)
        {
            _pendingOutputRequests++;
            return _opening;
        }
    }

    internal void EndOutputRequest()
    {
        TaskCompletionSource? pending;
        lock (RouteGate) { pending = --_pendingOutputRequests == 0 ? _outputDemand : null; }
        pending?.TrySetResult();
    }

    internal void WakeOutput()
    {
        OutputSignal.ControlChanged();
        Volatile.Read(ref _outputDemand)?.TrySetResult();
    }

    internal async ValueTask<TaskCompletionSource> StartOutputAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = _host.Output
            ?? throw new AudioUnavailableException("The platform has no audio output.");
        TaskCompletionSource opening;
        while (true)
        {
            Task retiring;
            lock (RouteGate)
            {
                Lifetime.ThrowIfCancellationRequested();
                if (_outputOwner?.CloseTimedOut == true) { throw ClosingUnavailable(); }
                if (_outputRetired is null)
                {
                    opening = OpenOutput(provider);
                    break;
                }
                retiring = _outputRetired.Task;
            }
            await retiring.WaitAsync(cancellationToken);
        }
        await opening.Task.WaitAsync(cancellationToken);
        lock (RouteGate)
        {
            Lifetime.ThrowIfCancellationRequested();
            VerifyOutputAdmission(opening);
        }
        return opening;
    }

    internal void VerifyOutputAdmission(TaskCompletionSource? opening)
    {
        if (opening is null || !ReferenceEquals(_opening, opening) || _outputRetired is not null)
        {
            throw new AudioUnavailableException("The audio route retired before playback was admitted.");
        }
        if (_outputOwner?.CloseTimedOut == true) { throw ClosingUnavailable(); }
    }

    private TaskCompletionSource OpenOutput(IAudioOutputProvider provider)
    {
        if (_opening is { } existing) { return existing; }
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _opening = opening;
        StartOutputOwner(provider, opening);
        return opening;
    }

    internal void Stop(AudioVoice voice)
    {
        CompleteVoice(voice, new(false));
        WakeOutput();
    }

    internal void Remove(AudioPlayer player)
    {
        lock (Gate)
        {
            int slot = Array.IndexOf(_players, player);
            if (slot != -1) { Volatile.Write(ref _players[slot], null); }
        }
        WakeOutput();
    }

    internal bool ReserveInput(object input)
    {
        lock (Gate) { return _inputs.Add(input); }
    }

    internal void ReleaseInput(object input)
    {
        lock (Gate) { _inputs.Remove(input); }
    }

    internal void Post(Action action)
    {
        if (!Volatile.Read(ref _ended)) { _host.Post(new PostedWork(action)); }
    }

    internal void End()
    {
        AudioPlayer[] players;
        IAudioOutput? output;
        lock (RouteGate)
        {
            if (_ended) { return; }
            Volatile.Write(ref _ended, true);
            _opening?.TrySetCanceled();
            _outputRetired?.TrySetCanceled();
            for (int slot = 0; slot < _voices.Length; slot++)
            {
                if (ReadVoice(slot) is { } voice) { CompleteVoice(voice, new(false)); }
            }
            // The background pump exclusively disposes its native route after cancellation.
            output = _backgroundOutput is null ? _host.ActiveOutput : null;
            if (_backgroundOutput is null) { _host.ActiveOutput = null; }
        }
        lock (Gate) { players = _players.OfType<AudioPlayer>().ToArray(); }
        var failures = default(CleanupFailures);
        foreach (var player in players) { player.PrepareShutdown(); }
        if (_media is { } registration) { failures.Capture(registration, static lease => lease.Retire()); }
        foreach (var player in players) { player.RetireAtShutdown(ref failures); }
        failures.Capture(_host, static host => host.Cancel());
        WakeOutput();
        if (output is not null) { failures.Capture(output, static active => active.Dispose()); }
        failures.ThrowIfAny();
    }

    private sealed record OutputGeometry(int BlockFrames, int PrerollFrames, bool Prepared);
}
