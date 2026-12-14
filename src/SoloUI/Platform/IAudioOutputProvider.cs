using SoloUI.Audio;
namespace SoloUI.Platform;

internal interface IAudioOutputProvider
{
    // The route requires a single output owner off the UI thread.
    bool UseBackgroundOutput => false;
    ValueTask<IAudioOutput> OpenAsync(CancellationToken cancellationToken);
}

internal interface IAudioOutput : IDisposable
{
    PcmFormat Format { get; }
    int BlockFrames { get; }
    // Decoded source frames to have ready before the initial device refill burst.
    int PrerollFrames => BlockFrames;
    // Return the number of previously submitted frames still queued at this point.
    ValueTask<int> WaitForBlockAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    ValueTask WriteAsync(ReadOnlyMemory<float> samples, CancellationToken cancellationToken);
}

internal interface IPreparedAudioOutput : IAudioOutput
{
    // Last validated progress on the route owner, readable after a failed native operation without querying the device.
    long LastConfirmedFrames => 0;

    ValueTask StartAsync(CancellationToken cancellationToken);

    // The enabled readiness predicates are alternatives. Zero writable plus MaxValue returns a snapshot.
    // The inclusive consumption watermark is monotonic, bounded by submitted frames and zero before Start.
    // Cancellation wakes this wait and leaves the configured route usable.
    ValueTask<AudioOutputProgress> WaitAsync(int minimumWritableFrames, long consumedWatermark,
        CancellationToken cancellationToken);

    // Acknowledge the submitted tail for finite playback while no supplier has PCM ready.
    // Cancellation leaves the route available for newly published samples.
    ValueTask<AudioOutputProgress> DrainAsync(long finalFrame, CancellationToken cancellationToken) =>
        WaitAsync(0, finalFrame, cancellationToken);

    // At a quiescent route, report valid progress at an earlier voice fence without waiting for later audio.
    ValueTask<AudioOutputProgress> AcknowledgeAsync(long frame, CancellationToken cancellationToken) =>
        WaitAsync(0, frame, cancellationToken);
}

internal readonly record struct AudioOutputProgress(int WritableFrames, long ConsumedFrames);

internal interface IIndependentAudioClips
{
    ValueTask<Result<AudioVoice, Exception>?> TryPlayClipAsync(AudioService service, SoundClip clip, float gain,
        CancellationToken cancellationToken);
    void SetGain(float gain);
}

internal interface IMediaSessionProvider
{
    ValueTask<IMediaSession> OpenAsync(Window? owner, Action<MediaAction, TimeSpan, long> receive, CancellationToken cancellationToken);
}

internal interface IMediaSession : IDisposable
{
    MediaAction Actions { get; }
    MediaMetadataFields MetadataFields => MediaMetadataFields.None;
    void Update(AudioPlayback playback, AudioMetadata? metadata, long item, MediaAction actions, bool discontinuity);
}
