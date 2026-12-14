using QuickJS.Aot.Binding;
using System.Text.Json;
using SoloUI.Audio;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionView
{
    internal string GetAudioState(int id) => FindTabAudio(id) is { } audio
        ? audio.ReadState() : ExtensionRuntime.ScriptFailure("retired", "This tab audio has stopped.");

    internal string RetryAudio(int id) => FindTabAudio(id) is { } audio
        ? audio.Retry() : ExtensionRuntime.ScriptFailure("retired", "This tab audio has stopped.");

    private TabAudio? FindTabAudio(int id) => _resources.GetValueOrDefault(id) as TabAudio;

    private readonly Dictionary<TabAudio, StackPanel> _audioFeedback = [];

    private void ShowAudioFeedback(TabAudio audio, string message)
    {
        if (!IsLive || _audioFeedback.ContainsKey(audio)) return;
        var retry = new Button { Name = "RetryTabAudio", Text = "Retry audio" };
        retry.Click += (_, _) =>
        {
            _ = audio.Retry();
            return default;
        };
        var label = new Label { Text = message, Wrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Dock = Edges.Bottom, Padding = new(8), Spacing = 4, Controls = [label, retry] };
        _audioFeedback.Add(audio, panel);
        ViewSurface.Body.Insert(0, panel);
    }

    private void ClearAudioFeedback(TabAudio audio)
    {
        if (_audioFeedback.Remove(audio, out var panel)) panel.Dispose();
    }

    private sealed class TabAudio(ExtensionView owner, string path, byte[] asset, bool repeat, bool whileActive, float gain)
        : TabResource
    {
        private enum State { Idle, Starting, Playing, Ended, Failed }
        private State _state;
        private string? _error;
        private AudioPlayer? _player;
        private bool _wanted;
        private int _generation;
        private Task _starting = Task.CompletedTask;
        private Task _retiring = Task.CompletedTask;

        internal string ReadState()
        {
            string state = _state.ToString().ToLowerInvariant();
            string error = _error is null ? "null" : $"\"{JsonEncodedText.Encode(_error)}\"";
            return $"{{\"ok\":true,\"value\":{{\"state\":\"{state}\",\"error\":{error}}}}}";
        }

        internal string Retry()
        {
            if (!_wanted || _state != State.Failed)
                return ExtensionRuntime.ScriptFailure("unavailable", "Retry is available for failed audio in its active tab.");
            Begin();
            return JsViewValues.Success;
        }

        internal override void Update(bool mounted, bool active)
        {
            bool wanted = mounted && (active || !whileActive);
            if (_wanted == wanted) return;
            _wanted = wanted;
            if (!wanted)
            {
                _ = StopAttempt();
                if (_state is State.Starting or State.Playing) _state = State.Idle;
            }
            else if (_state != State.Failed) { Begin(); }
        }

        private void Begin()
        {
            owner.ClearAudioFeedback(this);
            _error = null;
            _state = State.Starting;
            _starting = StartAsync(++_generation, _retiring);
        }

        private bool IsCurrent(int generation) => generation == _generation && _wanted && owner.IsLive;

        private async Task StartAsync(int generation, Task retirement)
        {
            try
            {
                await retirement.WaitAsync(CancellationToken.None);
                if (!IsCurrent(generation)) return;
                var created = owner.Content.Window?.Host?.Application.Audio.CreatePlayer();
                if (created is not { IsSuccess: true } result)
                {
                    Failed(created?.Error ?? new AudioUnavailableException("The audio owner is unavailable."));
                    return;
                }
                var player = _player = result.Value;
                player.Gain = gain;
                player.PlaybackChanged += PlaybackChanged;
                var input = new MemoryStream(asset, writable: false);
                var loaded = repeat ? await player.LoadRepeatingAsync(input, default) : await player.LoadAsync(input, leaveOpen: false);
                if (!IsCurrent(generation)) return;
                if (!loaded.IsSuccess) { Failed(loaded.Error); return; }
                var played = await player.PlayAsync();
                if (!IsCurrent(generation)) return;
                if (!played.IsSuccess) { Failed(played.Error); return; }
                _state = State.Playing;
            }
            catch (Exception error) when (AudioWork.IsExpected(error) || error is ObjectDisposedException)
            {
                if (IsCurrent(generation)) Failed(error);
            }
        }

        private void PlaybackChanged(object? sender, EventArgs args)
        {
            if (sender is not AudioPlayer player || !ReferenceEquals(_player, player)) return;
            if (player.Playback.State == AudioPlaybackState.Ended)
            {
                _state = State.Ended;
                _ = StopAttempt();
            }
            else if (player.Playback.Error is { } error) Failed(error);
        }

        private void Failed(Exception error)
        {
            _ = StopAttempt();
            _state = State.Failed;
            _error = ExtensionSettings.FormatFailure(error);
            owner.ShowAudioFeedback(this, $"Could not play {path}. {_error}");
        }

        private Task StopAttempt()
        {
            _generation++;
            var start = _starting;
            _starting = Task.CompletedTask;
            if (_player is not { } player)
            {
                if (!start.IsCompletedSuccessfully) _retiring = Task.WhenAll(_retiring, start);
                return _retiring;
            }
            _player = null;
            player.PlaybackChanged -= PlaybackChanged;
            _retiring = Task.WhenAll(_retiring, start, player.DisposeAsync().AsTask());
            return _retiring;
        }

        internal override Task Retire()
        {
            _wanted = false;
            owner.ClearAudioFeedback(this);
            return StopAttempt();
        }
    }
}
