namespace SoloUI.Audio;

/// <summary>Controls one admitted playback of a short sound.</summary>
public sealed class AudioVoice : IDisposable
{
    private readonly AudioService _service;
    private readonly TaskCompletionSource<Result<bool, Exception>> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal AudioVoice(AudioService service, SoundClip clip, float gain)
    {
        _service = service;
        Clip = clip;
        Gain = gain;
        Kernel = clip.OutputKernel;
    }

    internal SoundClip Clip { get; }
    internal float Gain { get; }
    internal AudioResampler Kernel { get; }
    internal Action? WorkerStop { get; init; }
    internal int OutputSlot { get; init; } = -1;
    internal long FramesMixed { get; set; }
    internal long MixedThrough { get; set; }
    internal long? EndFrame { get; set; }
    internal int PreparedFrames => EndFrame is not null ? 0 :
        checked((int)(((long)Clip.Samples.Length / Clip.Format.Channels * AudioReadBuffer.Rate
            + Clip.Format.SampleRate - 1) / Clip.Format.SampleRate - FramesMixed));

    /// <summary>Completes with true after playback, false after an explicit stop, or a playback failure.</summary>
    public ValueTask<Result<bool, Exception>> Completion => new(_completed.Task);

    /// <summary>Stops new submissions for this voice. Already submitted audio may finish.</summary>
    public void Stop()
    {
        if (WorkerStop is { } stop) { stop(); }
        else { _service.Stop(this); }
    }

    /// <summary>Stops the voice.</summary>
    public void Dispose() => Stop();

    internal void Complete(Result<bool, Exception> result) => _completed.TrySetResult(result);
}
