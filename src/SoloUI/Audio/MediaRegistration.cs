using SoloUI.Platform;

namespace SoloUI.Audio;

public sealed partial class AudioService
{
    private MediaRegistration? _media;
    private bool _mediaOpening;

    /// <summary>Publishes one player's state and supported commands to the operating system.</summary>
    public async ValueTask<Result<MediaRegistration, Exception>> RegisterMediaAsync(AudioPlayer player, Window? owner = null,
        Func<MediaAction, ValueTask>? playlistAction = null, CancellationToken cancellationToken = default)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(player);
        lock (Gate)
        {
            if (player.IsRetired || Array.IndexOf(_players, player) == -1)
            {
                throw new ArgumentException("Supply a live player from this application.", nameof(player));
            }
        }
        if (_host.Media is not { } provider)
        {
            return new(new AudioUnavailableException("The platform has no media-session service."));
        }
        if (owner is not null && !_host.Owns(owner))
        {
            throw new ArgumentException("Supply a shown window from this application.", nameof(owner));
        }
        if (_media is not null || _mediaOpening)
        {
            return new(new AudioUnavailableException("Dispose the current media registration before replacing it."));
        }
        _mediaOpening = true;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Lifetime);
        var lease = new MediaRegistration(this, player, owner?.Host, playlistAction);
        _media = lease;
        bool opened = false;
        try
        {
            await lease.OpenAsync(provider, owner, request);
            opened = true;
            return new(lease);
        }
        catch (Exception error) when (AudioWork.IsExpected(error)) { return new(error); }
        finally
        {
            _mediaOpening = false;
            if (!opened) { lease.Retire(); }
        }
    }

    internal void UpdateMedia(AudioPlayer player)
    {
        if (_media is not { } registration || registration.Player != player) { return; }
        try { registration.Update(); }
        catch (Exception error) when (AudioWork.IsExpected(error))
        {
            registration.Retire();
        }
    }

    internal void RetireMedia(MediaRegistration registration)
    {
        if (_media == registration) { _media = null; }
    }

    internal void RetireMedia(WindowHost host)
    {
        if (_media?.Owner == host) { _media.Retire(); }
    }

    internal void RetireMedia(AudioPlayer player)
    {
        if (_media?.Player == player) { _media.Retire(); }
    }

    internal void Post(Func<ValueTask> action)
    {
        if (!Volatile.Read(ref _ended)) { _host.Post(new PostedWork(action)); }
    }
}

/// <summary>Owns the operating system's registration for a player until disposed.</summary>
public sealed class MediaRegistration : IDisposable
{
    private readonly AudioService _service;
    private readonly Func<MediaAction, ValueTask>? _playlistAction;
    private IMediaSession? _session;
    private CancellationTokenSource? _opening;
    private CancellationTokenSource? _transport = new();
    private long _item;
    private long _timeline;

    internal MediaRegistration(AudioService service, AudioPlayer player, WindowHost? owner, Func<MediaAction, ValueTask>? playlistAction)
    {
        _service = service;
        _playlistAction = playlistAction;
        Player = player;
        Owner = owner;
    }

    internal AudioPlayer Player { get; }
    internal WindowHost? Owner { get; }

    /// <summary>Gets the transport actions supported by the provider and the supplied playlist callback.</summary>
    public MediaAction Actions => (_session?.Actions ?? MediaAction.None) &
        (_playlistAction is null ? ~(MediaAction.Next | MediaAction.Previous) : (MediaAction)(-1));

    /// <summary>Gets the metadata fields the current provider can publish.</summary>
    public MediaMetadataFields MetadataFields => _session?.MetadataFields ?? MediaMetadataFields.None;

    internal async ValueTask OpenAsync(IMediaSessionProvider provider, Window? owner, CancellationTokenSource request)
    {
        _opening = request;
        try
        {
            request.Token.ThrowIfCancellationRequested();
            var session = await provider.OpenAsync(owner, Receive, request.Token);
            if (request.IsCancellationRequested)
            {
                session.Dispose();
                request.Token.ThrowIfCancellationRequested();
            }
            _session = session;
            Update();
        }
        finally { _opening = null; }
    }

    private MediaAction AvailableActions => Actions & (Player.Playback.Actions |
        (Player.Playback.State == AudioPlaybackState.Empty ? MediaAction.None : MediaAction.Next | MediaAction.Previous));

    internal void Update()
    {
        bool discontinuity = _item == Player.Item && _timeline != Player.TimelineRevision;
        _item = Player.Item;
        _timeline = Player.TimelineRevision;
        _session?.Update(Player.Playback, Player.Metadata, _item, AvailableActions, discontinuity);
    }

    private void Receive(MediaAction action, TimeSpan position, long item) => _service.Post(async () =>
    {
        if (_transport is not { } transport) { return; }
        var token = transport.Token;
        bool Admit() => !token.IsCancellationRequested && Owner?.IsRetiring != true &&
            Player.Item == item && (AvailableActions & action) == action;
        if (action == MediaAction.None || !Admit()) { return; }
        switch (action)
        {
            case MediaAction.Play: _ = await Player.PlayAsync(Admit, token); break;
            case MediaAction.Pause: Player.Pause(); break;
            case MediaAction.Stop: _ = await Player.StopAsync(Admit, token); break;
            case MediaAction.Seek when position >= TimeSpan.Zero: _ = await Player.SeekAsync(position, Admit, token); break;
            case MediaAction.Next or MediaAction.Previous when _playlistAction is not null:
                await _playlistAction(action);
                break;
        }
    });

    /// <summary>Clears the system registration and retires incoming commands.</summary>
    public void Dispose()
    {
        if (_session is null) { return; }
        _service.VerifyOwnerThread();
        Retire();
    }

    internal void Retire()
    {
        var session = _session;
        _session = null;
        _service.RetireMedia(this);
        var failures = default(CleanupFailures);
        if (_transport is { } transport)
        {
            _transport = null;
            failures.Capture(transport, static commands =>
            {
                try { commands.Cancel(); }
                finally { commands.Dispose(); }
            });
        }
        if (_opening is { } opening) { failures.Capture(opening, static request => request.Cancel()); }
        if (session is not null) { failures.Capture(session, static provider => provider.Dispose()); }
        failures.ThrowIfAny();
    }
}
