using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserAudioWorker : IAudioServiceHost, IDisposable
{
    private static BrowserAudioWorker? _current;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly AudioService _audio;
    private readonly Dictionary<int, AudioVoice> _clips = [];
    private readonly Dictionary<int, CancellationTokenSource> _admittingClips = [];

    private BrowserAudioWorker() => _audio = new AudioService(this, _lifetime.Token);

    [JSExport]
    internal static void Start()
    {
        _current ??= new BrowserAudioWorker();
    }

    [JSExport]
    internal static async Task<string?> PlayClip(int id, byte[] samples, int rate, int channels, double gain)
    {
        var host = Current;
        var clip = SoundClip.FromPcm(new PcmFormat(rate, channels), MemoryMarshal.Cast<byte, float>(samples));
        using var request = new CancellationTokenSource();
        host._admittingClips.Add(id, request);
        Result<AudioVoice, Exception> playing;
        try { playing = await host._audio.PlayAsync(clip, (float)gain, request.Token); }
        finally { host._admittingClips.Remove(id); }
        if (!playing.IsSuccess) { return playing.Error?.Message; }
        var voice = playing.Value;
        host._clips.Add(id, voice);
        _ = host.FinishClipAsync(id, voice);
        return null;
    }

    private async Task FinishClipAsync(int id, AudioVoice voice)
    {
        var completion = await voice.Completion;
        _clips.Remove(id);
        ReportClip(id, completion.IsSuccess && completion.Value, completion.Error?.Message);
    }

    [JSExport]
    internal static void StopClip(int id)
    {
        if (Current._admittingClips.TryGetValue(id, out var request)) { request.Cancel(); }
        if (Current._clips.TryGetValue(id, out var voice)) { voice.Stop(); }
    }

    [JSExport]
    internal static void SetGain(double gain) => Current._audio.Gain = (float)gain;

    [JSExport]
    internal static void Stop()
    {
        var host = _current;
        _current = null;
        host?.Dispose();
    }

    public void Dispose() => _audio.End();

    private static BrowserAudioWorker Current => _current ?? throw new InvalidOperationException("The audio worker is not running.");

    IAudioOutputProvider? IAudioServiceHost.Output => BrowserAudio.Output;
    IMediaSessionProvider? IAudioServiceHost.Media => null;
    IAudioOutput? IAudioServiceHost.ActiveOutput { get; set; }

    void IAudioServiceHost.VerifyOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != _thread) { throw new InvalidOperationException("The audio worker owns playback."); }
    }

    void IAudioServiceHost.VerifyAccess() => ((IAudioServiceHost)this).VerifyOwnerThread();
    bool IAudioServiceHost.Owns(Window window) => false;
    void IAudioServiceHost.Post(PostedWork work) => PostCallback(() => _ = RunPostedAsync(work));
    void IAudioServiceHost.WakePlaybackProgress() =>
        ((IAudioServiceHost)this).Post(new PostedWork(_audio.PublishPlaybackProgress));
    bool IAudioServiceHost.RunPlaybackProgress(in PostedWork work)
    {
        if (_lifetime.IsCancellationRequested) { return false; }
        _ = RunPostedAsync(work);
        return !_lifetime.IsCancellationRequested;
    }

    void IAudioServiceHost.Cancel()
    {
        try { _lifetime.Cancel(); }
        finally { _lifetime.Dispose(); }
    }

    [JSImport("post", "soloui-audio-worker")]
    private static partial void PostCallback([JSMarshalAs<JSType.Function>] Action callback);

    private static async Task RunPostedAsync(PostedWork work)
    {
        try { await work.Run(); }
        catch (Exception error) when (AudioWork.IsExpected(error)) { ReportError(error.Message); }
    }

    [JSImport("reportError", "soloui-audio-worker")]
    private static partial void ReportError(string message);

    [JSImport("reportClip", "soloui-audio-worker")]
    private static partial void ReportClip(int id, bool played, string? error);
}
