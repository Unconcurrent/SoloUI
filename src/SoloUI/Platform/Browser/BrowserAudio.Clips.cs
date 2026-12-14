using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserAudio
{
    private readonly Dictionary<int, AudioVoice> _clips = [];
    private int _nextClip;

    async ValueTask<Result<AudioVoice, Exception>?> IIndependentAudioClips.TryPlayClipAsync(AudioService service,
        SoundClip clip, float gain, CancellationToken cancellationToken)
    {
        if (!HasWorker()) { return null; }
        if (_clips.Count == 32) { return Failure(new AudioUnavailableException("The sound voice capacity is in use.")); }
        int id = ++_nextClip;
        var voice = new AudioVoice(service, clip, gain) { WorkerStop = () => StopWorkerClip(id) };
        _clips.Add(id, voice);
        bool admitted = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetWorkerGain(service.Gain);
            int result = await StartWorkerClip(id, MemoryMarshal.AsBytes(clip.Samples.AsSpan()).ToArray(), clip.Format.SampleRate,
                clip.Format.Channels, gain).WaitAsync(cancellationToken);
            if (result == -2) { return null; }
            if (result == -1) { return Failure(new AudioActivationRequiredException()); }
            if (result == 0) { return Failure(new AudioUnavailableException("The browser audio worker could not start playback.")); }
            admitted = true;
            return new Result<AudioVoice, Exception>(voice);
        }
        catch (OperationCanceledException error)
        {
            StopWorkerClip(id);
            return Failure(error);
        }
        catch (JSException error)
        {
            StopWorkerClip(id);
            return Failure(new AudioUnavailableException("The browser audio worker failed.", error));
        }
        finally
        {
            if (!admitted) { _clips.Remove(id); }
        }

        static Result<AudioVoice, Exception> Failure(Exception error) => new(error);
    }

    void IIndependentAudioClips.SetGain(float gain)
    {
        if (HasWorker()) { SetWorkerGain(gain); }
    }

    [JSExport]
    internal static void ReceiveClip(int id, bool played, string? error)
    {
        if (Instance._clips.Remove(id, out var voice))
        {
            voice.Complete(error is null ? new(played) : new(new AudioUnavailableException(error)));
        }
    }

    [JSImport("hasWorker", "soloui-audio")]
    private static partial bool HasWorker();
    [JSImport("workerClip", "soloui-audio")]
    private static partial Task<int> StartWorkerClip(int id, byte[] samples,
        int rate, int channels, double gain);
    [JSImport("workerStop", "soloui-audio")]
    private static partial void StopWorkerClip(int id);
    [JSImport("workerGain", "soloui-audio")]
    private static partial void SetWorkerGain(double gain);
}
