using System.Runtime.InteropServices.JavaScript;
using SoloUI.Audio;

namespace BrowserConsumer;

internal static partial class Program
{
    private const int _rate = 48_000;
    private static SoundClip? _cue;
    private static AudioPlayer? _track;
    private static MediaRegistration? _media;

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static async Task<string> PrepareAudio()
    {
        if (_runtime is not { } runtime || _window is not { } owner) { return "Open the editor to use audio."; }
        if (!runtime.Application.Audio.SupportsOutput) { return "Web Audio output is unavailable."; }
        var created = runtime.Application.Audio.CreatePlayer();
        if (!created.IsSuccess) { return created.Error.Message; }
        _track = created.Value;
        var loaded = await _track.LoadPcmAsync(new SampleTrack(), new AudioMetadata { Title = "SoloUI test tone" }, leaveOpen: false);
        if (!loaded.IsSuccess)
        {
            await ReleaseAudio();
            return loaded.Error.Message;
        }
        if (runtime.Application.Audio.SupportsMediaSession)
        {
            var registered = await runtime.Application.Audio.RegisterMediaAsync(_track, owner);
            if (registered.IsSuccess) { _media = registered.Value; }
        }
        return string.Empty;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static async Task<string> PlayCue()
    {
        if (_runtime is not { } runtime) { return "The editor is closed."; }
        if (_cue is null)
        {
            var samples = new float[_rate / 8];
            for (int i = 0; i < samples.Length; i++) { samples[i] = Sample(i, 660, samples.Length); }
            _cue = SoundClip.FromPcm(new(_rate, 1), samples);
        }
        var voice = await runtime.Application.Audio.PlayAsync(_cue);
        if (!voice.IsSuccess) { return voice.Error.Message; }
        var completion = await voice.Value.Completion;
        return completion.IsSuccess ? completion.Value ? "Cue played." : "Cue stopped." : completion.Error.Message;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static async Task<string> PlayTrack()
    {
        if (_track is not { } track) { return "The tone is unavailable."; }
        var result = await track.PlayAsync();
        return result.IsSuccess ? "Playing tone." : result.Error.Message;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static async Task<string> StopTrack()
    {
        if (_track is not { } track) { return "The tone is unavailable."; }
        var result = await track.StopAsync();
        return result.IsSuccess ? "Tone stopped." : result.Error.Message;
    }

    private static async ValueTask ReleaseAudio()
    {
        _media?.Dispose();
        _media = null;
        if (_track is { } track)
        {
            _track = null;
            await track.DisposeAsync();
        }
    }

    private static float Sample(int frame, double frequency, int length) =>
        0.12f * (float)(Math.Sin(2 * Math.PI * frequency * frame / _rate) * Math.Sin(Math.PI * frame / length));

    private sealed class SampleTrack : IPcmSource
    {
        private const int _length = 3 * _rate;
        private int _frame;

        public PcmFormat Format => new(_rate, 1);
        public TimeSpan? Duration => TimeSpan.FromSeconds(3);
        public bool CanSeek => true;

        public ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(samples.Length, _length - _frame);
            var target = samples.Span;
            for (int i = 0; i < count; i++) { target[i] = Sample(_frame++, 330, _length); }
            return new(count);
        }

        public ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _frame = (int)Math.Clamp(position.TotalSeconds * _rate, 0, _length);
            return new(TimeSpan.FromSeconds((double)_frame / _rate));
        }

        public ValueTask DisposeAsync() => default;
    }
}
