namespace SoloUI.Audio;

internal enum AudioRemoteCommand { Play, Pause, Seek, Stop, Gain }

internal readonly record struct AudioRemoteSnapshot(AudioPlayback Playback, long Item, long Timeline, TimeSpan? Landed = null);

internal interface IAudioRemotePlayers
{
    IAudioRemotePlayer? CreateRemotePlayer(Action<AudioRemoteSnapshot> changed);
}

internal interface IAudioRemotePlayer : IAsyncDisposable
{
    // Null is an unavailable transport before any input has been admitted.
    ValueTask<AudioRemoteSnapshot?> LoadAsync(AudioInputLease input, CancellationToken token);
    ValueTask<AudioRemoteSnapshot> ExecuteAsync(AudioRemoteCommand command, double value, CancellationToken token);
    void Change(AudioRemoteCommand command, double value);
}

public sealed partial class AudioPlayer
{
    private IAudioRemotePlayer? _remote;
    private long _remoteItem;
    private long _remoteTimeline;

    private async ValueTask<bool> TryLoadRemoteAsync(AudioInputLease input, AudioMetadata? metadata, CancellationToken token)
    {
        if (_source is not null && _remote is null) { return false; }
        var remote = _remote ??= _service.CreateRemotePlayer(RemoteChanged);
        if (remote is null) { return false; }
        var result = await remote.LoadAsync(input, token);
        if (result is not { } loaded)
        {
            _remote = null;
            _remoteItem = 0;
            await remote.DisposeAsync();
            return false;
        }

        var previous = _source;
        _source = input;
        Metadata = metadata;
        _remoteItem = loaded.Item;
        _remoteTimeline = loaded.Timeline;
        Item++;
        remote.Change(AudioRemoteCommand.Gain, _gain);
        PublishPlayback(loaded.Playback);
        if (previous is not null)
        {
            try { await previous.DisposeAsync(); }
            finally { _inputs.Remove(previous); }
        }
        return true;
    }

    private void RemoteChanged(AudioRemoteSnapshot snapshot)
    {
        if (_disposed || snapshot.Item < _remoteItem || _remoteItem == 0) { return; }
        var playback = snapshot.Playback;
        if (snapshot.Item == _remoteItem && snapshot.Timeline < _remoteTimeline) { return; }
        if (snapshot.Item != _remoteItem)
        {
            // A new item's metadata is committed by Load. A forward-only Stop can clear it here.
            if (playback.State != AudioPlaybackState.Empty) { return; }
            _remoteItem = snapshot.Item;
            Item++;
            Metadata = null;
        }
        if (snapshot.Timeline != _remoteTimeline)
        {
            _remoteTimeline = snapshot.Timeline;
            TimelineRevision++;
        }
        PublishPlayback(playback);
    }

    private async ValueTask<AudioRemoteSnapshot> ExecuteRemoteAsync(
        AudioRemoteCommand command, double value, CancellationToken token)
    {
        var remote = _remote ?? throw new InvalidOperationException("The player has no remote transport.");
        var snapshot = await remote.ExecuteAsync(command, value, token);
        RemoteChanged(snapshot);
        if (snapshot.Playback.State == AudioPlaybackState.Empty && _source is not null)
        {
            await RetireSourceAsync();
        }
        return snapshot;
    }
}
