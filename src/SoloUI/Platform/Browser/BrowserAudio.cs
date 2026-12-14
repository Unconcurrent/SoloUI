using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserAudio : IAudioOutputProvider, IMediaSessionProvider, IIndependentAudioClips, IAudioRemotePlayers
{
    private static BrowserAudio Instance { get; } = new();
    internal static IAudioOutputProvider? Output => HasOutput() ? Instance : null;
    internal static IMediaSessionProvider? Media => HasMedia() ? Instance : null;

    [JSExport]
    internal static void ReceiveMediaAction(int action, double seconds, double item) =>
        Instance.Receive((MediaAction)action, seconds, item);
    private Action<MediaAction, TimeSpan, long>? _receive;
    private int _nextRoute;

    public async ValueTask<IAudioOutput> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int route = ++_nextRoute;
        // JavaScript can finish opening after the dispatcher's last turn, so cancellation must reach the route ID directly.
        using var retirement = cancellationToken.UnsafeRegister(static state =>
        {
            if (state is int id) { CloseAudio(id); }
        }, route);
        int result = await OpenAudio(route);
        cancellationToken.ThrowIfCancellationRequested();
        if (result == -1) { throw new AudioActivationRequiredException(); }
        if (result != route) { throw new AudioUnavailableException("Web Audio output is unavailable."); }
        int preroll = WritableAudio(route);
        if (preroll <= 0)
        {
            CloseAudio(route);
            throw new AudioUnavailableException("Web Audio returned no writable capacity.");
        }
        return new BrowserOutput(route, preroll);
    }

    public ValueTask<IMediaSession> OpenAsync(Window? owner, Action<MediaAction, TimeSpan, long> receive,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int supported = OpenMedia();
        if (supported < 0) { throw new AudioUnavailableException("Browser media controls are unavailable."); }
        _receive = receive;
        return new(new BrowserMedia(this, (MediaAction)supported, receive));
    }

    internal void Receive(MediaAction action, double seconds, double item)
    {
        if (double.IsFinite(seconds) && seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds &&
            double.IsFinite(item) && item >= 0 && item <= long.MaxValue)
        {
            _receive?.Invoke(action, TimeSpan.FromSeconds(seconds), (long)item);
        }
    }

    private sealed class BrowserOutput(int route, int preroll) : IPreparedAudioOutput
    {
        private readonly byte[] _transfer = new byte[480 * 2 * sizeof(float)];
        private int _wait;
        private long _submitted;
        private long _confirmed;
        public PcmFormat Format => new(48_000, 2);
        public int BlockFrames => 480;
        public int PrerollFrames => preroll;
        public long LastConfirmedFrames => Confirm(ConfirmedAudio(route));

        private long Confirm(double frames)
        {
            if (frames > _confirmed && frames <= _submitted && frames == Math.Truncate(frames))
            {
                _confirmed = (long)frames;
            }
            return _confirmed;
        }

        public ValueTask StartAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!StartAudio(route)) { throw new AudioUnavailableException("The browser audio context could not start playback."); }
            return default;
        }

        public async ValueTask<AudioOutputProgress> WaitAsync(int minimumWritableFrames, long consumedWatermark,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int request = ++_wait;
            double watermark = consumedWatermark == long.MaxValue ? double.PositiveInfinity : consumedWatermark;
            try
            {
                double consumed = await WaitAudio(route, request, minimumWritableFrames, watermark).WaitAsync(cancellationToken);
                int writable = WritableAudio(route);
                if (consumed < 0 || writable < 0)
                {
                    throw new AudioUnavailableException("The browser audio context suspended or closed.");
                }
                return new(writable, Confirm(consumed));
            }
            finally
            {
                if (cancellationToken.IsCancellationRequested) { CancelWait(route, request); }
            }
        }

        public ValueTask WriteAsync(ReadOnlyMemory<float> samples, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = MemoryMarshal.AsBytes(samples.Span);
            bytes.CopyTo(_transfer);
            int frames = samples.Length / Format.Channels;
            if (!WriteAudio(route, _transfer.AsSpan(0, bytes.Length), frames))
            {
                throw new AudioUnavailableException("The browser audio output stopped accepting samples.");
            }
            _submitted += frames;
            return default;
        }

        public void Dispose() => CloseAudio(route);
    }

    private sealed class BrowserMedia(BrowserAudio owner, MediaAction actions,
        Action<MediaAction, TimeSpan, long> receive) : IMediaSession
    {
        public MediaAction Actions => actions;
        public MediaMetadataFields MetadataFields => (MediaMetadataFields)ReadMetadataFields();

        public void Update(AudioPlayback playback, AudioMetadata? metadata, long item, MediaAction actions, bool discontinuity) =>
            UpdateMedia((int)playback.State, playback.Position.TotalSeconds, playback.Duration?.TotalSeconds ?? -1,
                playback.CanSeek, metadata?.Title, metadata?.Artist, metadata?.Album, metadata?.Artwork?.AbsoluteUri, item,
                (int)actions);

        public void Dispose()
        {
            if (owner._receive != receive) { return; }
            owner._receive = null;
            CloseMedia();
        }
    }

    [JSImport("hasOutput", "soloui-audio")]
    private static partial bool HasOutput();
    [JSImport("hasMedia", "soloui-audio")]
    private static partial bool HasMedia();
    [JSImport("open", "soloui-audio")]
    private static partial Task<int> OpenAudio(int route);
    [JSImport("start", "soloui-audio")]
    private static partial bool StartAudio(int route);
    [JSImport("wait", "soloui-audio")]
    private static partial Task<double> WaitAudio(int route, int request, int minimumWritableFrames, double consumedWatermark);
    [JSImport("cancelWait", "soloui-audio")]
    private static partial void CancelWait(int route, int request);
    [JSImport("writable", "soloui-audio")]
    private static partial int WritableAudio(int route);
    [JSImport("lastConfirmed", "soloui-audio")]
    private static partial double ConfirmedAudio(int route);
    [JSImport("write", "soloui-audio")]
    private static partial bool WriteAudio(int route, [JSMarshalAs<JSType.MemoryView>] Span<byte> samples, int frames);
    [JSImport("close", "soloui-audio")]
    private static partial void CloseAudio(int route);
    [JSImport("openMedia", "soloui-audio")]
    private static partial int OpenMedia();
    [JSImport("metadataFields", "soloui-audio")]
    private static partial int ReadMetadataFields();
    [JSImport("updateMedia", "soloui-audio")]
    private static partial void UpdateMedia(int state, double position, double duration, bool canSeek, string? title,
        string? artist, string? album, string? artwork, double item, int actions);
    [JSImport("closeMedia", "soloui-audio")]
    private static partial void CloseMedia();
}
