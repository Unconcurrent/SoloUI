using System.Globalization;
using SoloUI.Audio;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Stock play, pause, stop and seek controls sharing one audio player's state.</summary>
public sealed class PlaybackBar : Control
{
    private readonly Button _play = new() { Text = "Play" };
    private readonly Button _stop = new() { Text = "Stop" };
    private readonly Label _time = new() { TextSelectable = false };
    private readonly SeekSlider _seek;
    private readonly StackPanel _body;
    private AudioPlayer? _player;

    /// <summary>Creates a playback bar. Bind its Player in application code.</summary>
    public PlaybackBar()
    {
        _seek = new SeekSlider(this) { Maximum = 1, SmallChange = 0.01f, LargeChange = 0.1f };
        _play.Click += PlayOrPauseAsync;
        _stop.Click += StopAsync;
        _body = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            CrossAlignment = Alignment.Center,
            Controls = [_play, _stop, _seek, _time],
        };
        AddPart(_body, above: false);
        Refresh();
    }

    /// <summary>Gets the playback bar's declared design surface.</summary>
    public static new DesignTable<PlaybackBar> DesignInfo { get; } =
        DesignTable.Extend<PlaybackBar>(Control.DesignInfo, static () => new PlaybackBar())
            .CodeOnly(nameof(Player), "The application supplies the live audio player.")
            .Value(nameof(ShowStop), static bar => bar.ShowStop, static (bar, value) => bar.ShowStop = value,
                static (PlaybackBar bar, out bool value) => !(value = bar.ShowStop),
                static bar => bar.ShowStop = true, CodeWriters.Boolean)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets whether the Stop button is shown.</summary>
    public bool ShowStop
    {
        get => _stop.Visible;
        set => _stop.Visible = value;
    }

    /// <summary>Gets or sets the player this control operates.</summary>
    public AudioPlayer? Player
    {
        get => _player;
        set
        {
            ThrowIfTerminal();
            if (_player == value) { return; }
            if (Window is not null && _player is { } old) { old.PlaybackChanged -= PlayerChanged; }
            _player = value;
            if (Window is not null && value is not null) { value.PlaybackChanged += PlayerChanged; }
            _seek.CancelPreview();
            Refresh();
        }
    }

    /// <inheritdoc/>
    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        if (_player is { } player) { player.PlaybackChanged += PlayerChanged; }
        Refresh();
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        if (_player is { } player) { player.PlaybackChanged -= PlayerChanged; }
        _seek.CancelPreview();
        base.OnDetached(window);
    }

    /// <inheritdoc/>
    protected override System.Drawing.SizeF MeasureCore(System.Drawing.SizeF available) => _body.Measure(available);

    /// <inheritdoc/>
    protected override void ArrangeCore(System.Drawing.SizeF size) => _body.Arrange(new(System.Drawing.PointF.Empty, size));

    private void PlayerChanged(object? sender, EventArgs args)
    {
        if (_seek.PreviewItem is long item && (item != _player?.Item || _seek.PreviewRevision != _player.TimelineRevision))
        {
            _seek.CancelPreview();
        }
        Refresh();
    }

    private void Refresh()
    {
        var playback = _player?.Playback;
        var actions = playback?.Actions ?? MediaAction.None;
        _play.Enabled = (actions & (MediaAction.Play | MediaAction.Pause)) != 0;
        _play.Text = playback?.State == AudioPlaybackState.Playing ? "Pause" : "Play";
        _stop.Enabled = (actions & MediaAction.Stop) != 0;
        _seek.Enabled = playback is { CanSeek: true, Duration.Ticks: > 0 };
        if (!_seek.HoldsPosition(_player))
        {
            var position = playback?.Position ?? TimeSpan.Zero;
            var duration = playback?.Duration;
            _seek.Value = duration is { Ticks: > 0 } known ? (float)Math.Clamp(position / known, 0, 1) : 0;
            UpdateTime(position, duration);
        }
    }

    private void UpdateTime(TimeSpan position, TimeSpan? duration) =>
        _time.Text = _player?.IsBuffering == true ? "Buffering…" :
            duration is { } length ? $"{ShowTime(position)} / {ShowTime(length)}" : ShowTime(position);

    private static string ShowTime(TimeSpan time) => time.TotalHours >= 1
        ? $"{(long)time.TotalHours}:{time.ToString(@"mm\:ss", CultureInfo.CurrentCulture)}"
        : time.ToString(@"m\:ss", CultureInfo.CurrentCulture);

    private async ValueTask PlayOrPauseAsync(object sender, ActivationEventArgs args)
    {
        if (_player is not { } player) { return; }
        if (player.Playback.State == AudioPlaybackState.Playing) { player.Pause(); }
        else
        {
            long item = player.Item;
            var result = await player.PlayAsync(() => Owns(player, item));
            if (!result.IsSuccess && result.Error is not OperationCanceledException)
            {
                await ReportFailureAsync(player, result.Error);
            }
        }
    }

    private async ValueTask StopAsync(object sender, ActivationEventArgs args)
    {
        if (_player is { } player)
        {
            long item = player.Item;
            var result = await player.StopAsync(() => Owns(player, item));
            if (!result.IsSuccess && result.Error is not OperationCanceledException)
            {
                await ReportFailureAsync(player, result.Error);
            }
        }
    }

    private bool Owns(AudioPlayer player, long item) =>
        _player == player && player.Item == item && Window?.Host is { IsRetiring: false };

    private ValueTask ReportFailureAsync(AudioPlayer player, Exception error) =>
        _player == player && Window?.Host is { IsRetiring: false } host ? host.Application.ReportBuiltInFailureAsync(this, error) : default;

    private sealed class SeekSlider(PlaybackBar owner) : Slider
    {
        internal long? PreviewItem { get; private set; }
        internal long PreviewRevision { get; private set; }
        private int _pointerGesture;
        private int _request;
        private long? _pendingItem;

        internal bool HoldsPosition(AudioPlayer? player) =>
            PreviewItem.HasValue || _pendingItem.HasValue && player?.Item == _pendingItem;

        internal void CancelPreview()
        {
            PreviewItem = null;
            _pendingItem = null;
            _request++;
        }

        private int BeginCommit(long item)
        {
            PreviewItem = null;
            _pendingItem = item;
            return ++_request;
        }

        protected override async ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button == PointerButton.Left && owner._player is { } player)
            {
                StartPreview(player);
                _pointerGesture = e.Gesture;
            }
            await base.OnPointerDown(e);
            if (!e.Handled) { CancelPreview(); }
            Preview();
        }

        protected override async ValueTask OnPointerMove(PointerEventArgs e)
        {
            if (PreviewItem is null) { return; }
            await base.OnPointerMove(e);
            Preview();
        }

        protected override async ValueTask OnPointerUp(PointerEventArgs e)
        {
            if (e.Button != PointerButton.Left || e.Gesture != _pointerGesture || PreviewItem is not long item ||
                owner._player is not { } player) { return; }
            await CommitAsync(player, item, PreviewRevision, Value, BeginCommit(item));
        }

        protected override async ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (PreviewItem is not null)
            {
                if (e.Key == Key.Escape)
                {
                    CancelPreview();
                    owner.Refresh();
                    e.Handled = true;
                }
                return;
            }
            float previous = Value;
            await base.OnKeyDown(e);
            if (previous != Value && owner._player is { } player)
            {
                await CommitAsync(player, player.Item, null, Value, BeginCommit(player.Item));
            }
        }

        protected override void OnTouchGesture(in TouchGesture gesture)
        {
            if (owner._player is not { } player) { return; }
            if (gesture.Phase == TouchGesturePhase.Started) { StartPreview(player); }
            if (PreviewItem is not long item) { return; }
            base.OnTouchGesture(gesture);
            Preview();
            if (gesture.Phase == TouchGesturePhase.Completed)
            {
                if (Window?.Host is not { } host) { CancelPreview(); return; }
                int request = BeginCommit(item);
                float value = Value;
                long revision = PreviewRevision;
                host.Application.Dispatcher.Post(() => CommitAsync(player, item, revision, value, request));
            }
            else if (gesture.Phase == TouchGesturePhase.Cancelled) { CaptureEnded(); }
        }

        private void StartPreview(AudioPlayer player)
        {
            CancelPreview();
            PreviewItem = player.Item;
            PreviewRevision = player.TimelineRevision;
        }

        internal override void CaptureEnded()
        {
            if (PreviewItem is null) { return; }
            CancelPreview();
            owner.Refresh();
        }

        private void Preview()
        {
            if (owner._player?.Playback.Duration is { } duration && PreviewItem is not null)
            {
                owner.UpdateTime(duration * Value, duration);
            }
        }

        private async ValueTask CommitAsync(AudioPlayer player, long item, long? revision, float value, int request)
        {
            bool Admit() => request == _request && owner.Owns(player, item) &&
                (revision is null || player.TimelineRevision == revision);
            try
            {
                if (!Admit() || player.Playback.Duration is not { } duration) { return; }
                owner.UpdateTime(duration * value, duration);
                var result = await player.SeekAsync(duration * value, Admit);
                if (!result.IsSuccess && result.Error is not OperationCanceledException && request == _request)
                {
                    await owner.ReportFailureAsync(player, result.Error);
                }
            }
            finally
            {
                if (_request == request)
                {
                    _pendingItem = null;
                    owner.Refresh();
                }
            }
        }
    }
}
