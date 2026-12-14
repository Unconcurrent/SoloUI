using SoloUI.Audio;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.ComponentShowcase.Pages;

internal sealed class PlaybackPage : StackPanel
{
    private readonly PlaybackBar _bar = new();
    private readonly Label _status = new();
    private readonly Button _system = new() { Text = "Show in system media controls", Enabled = false };
    private readonly SoundClip _cue;
    private MediaRegistration? _registration;

    internal PlaybackPage()
    {
        Padding = new(16);
        CrossAlignment = Alignment.Start;
        float[] samples = new float[4800];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(0.15 * Math.Sin(2 * Math.PI * 660 * i / 48_000) * Math.Sin(Math.PI * i / samples.Length));
        }
        _cue = SoundClip.FromPcm(new PcmFormat(48_000, 1), samples);
        var cue = new Button { Text = "Play cue" };
        var load = new Button { Text = "Load generated track" };
        cue.Click += PlayCueAsync;
        load.Click += LoadAsync;
        _system.Click += RegisterAsync;
        Controls.Add(cue);
        Controls.Add(load);
        Controls.Add(_bar);
        Controls.Add(_system);
        Controls.Add(_status);
    }

    private async ValueTask PlayCueAsync(object sender, ActivationEventArgs args)
    {
        if (Application.Current is not { } app) { return; }
        var played = await app.Audio.PlayAsync(_cue);
        _status.Text = played.IsSuccess ? "Cue playing" : played.Error.Message;
    }

    private async ValueTask LoadAsync(object sender, ActivationEventArgs args)
    {
        if (Application.Current is not { } app) { return; }
        if (_bar.Player is null)
        {
            var created = app.Audio.CreatePlayer();
            if (!created.IsSuccess) { _status.Text = created.Error.Message; return; }
            _bar.Player = created.Value;
        }
        var player = _bar.Player ?? throw new InvalidOperationException();
        var loaded = await player.LoadPcmAsync(new GeneratedTrack(), new AudioMetadata { Title = "Generated track", Artist = "SoloUI" },
            leaveOpen: false);
        if (_bar.Player != player) { return; }
        _status.Text = loaded.IsSuccess ? "Track ready" : loaded.Error.Message;
        _system.Enabled = loaded.IsSuccess && app.Audio.SupportsMediaSession;
    }

    private async ValueTask RegisterAsync(object sender, ActivationEventArgs args)
    {
        if (Application.Current is not { } app || _bar.Player is not { } player || Window is not { } window) { return; }
        if (_registration is { } existing)
        {
            existing.Dispose();
            _registration = null;
            _system.Text = "Show in system media controls";
            return;
        }
        var opened = await app.Audio.RegisterMediaAsync(player, window);
        if (!opened.IsSuccess) { _status.Text = opened.Error.Message; return; }
        if (Window != window) { opened.Value.Dispose(); return; }
        _registration = opened.Value;
        _system.Text = "Remove from system media controls";
    }

    protected override void OnDetached(Window window)
    {
        _registration?.Dispose();
        _registration = null;
        _system.Text = "Show in system media controls";
        _system.Enabled = false;
        if (_bar.Player is { } player)
        {
            _bar.Player = null;
            if (Application.Current is { } app && app.IsRunning)
            {
                app.Dispatcher.Post(player.DisposeAsync);
            }
        }
        base.OnDetached(window);
    }

    private sealed class GeneratedTrack : IPcmSource
    {
        private const int _rate = 48_000;
        private const int _length = _rate * 16;
        private int _frame;

        public PcmFormat Format => new(_rate, 1);
        public TimeSpan? Duration => TimeSpan.FromSeconds((double)_length / _rate);
        public bool CanSeek => true;

        public ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(samples.Length, _length - _frame);
            for (int i = 0; i < count; i++, _frame++)
            {
                double frequency = 220 + _frame / _rate * 15;
                double phase = (double)(_frame % _rate) / _rate;
                samples.Span[i] = (float)(0.10 * Math.Sin(2 * Math.PI * frequency * phase) * Math.Sin(Math.PI * phase));
            }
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
