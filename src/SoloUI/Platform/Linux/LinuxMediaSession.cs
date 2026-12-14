using System.Globalization;
using System.Runtime.Versioning;

using SoloUI.Audio;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxServices : IMediaSessionProvider
{
    public IMediaSessionProvider MediaSession => this;

    ValueTask<IMediaSession> IMediaSessionProvider.OpenAsync(Window? owner, Action<MediaAction, TimeSpan, long> receive,
        CancellationToken cancellationToken) => _desktop is { } desktop
        ? LinuxMediaSession.OpenAsync(desktop.Time, _busPoll, receive, cancellationToken)
        : ValueTask.FromException<IMediaSession>(new AudioUnavailableException("The Linux desktop session is unavailable."));
}

[SupportedOSPlatform("linux")]
internal sealed partial class LinuxMediaSession(DbusClient bus, LinuxBusPoll poll, Action<MediaAction, TimeSpan, long> receive)
    : IMediaSession
{
    private const string _path = "/org/mpris/MediaPlayer2";
    private const string _root = "org.mpris.MediaPlayer2";
    private const string _player = "org.mpris.MediaPlayer2.Player";
    private const string _properties = "org.freedesktop.DBus.Properties";
    private long _item;
    private AudioPlayback? _playback;
    private AudioMetadata? _metadata;
    private MediaAction _actions;
    private bool _disposed;

    public MediaMetadataFields MetadataFields =>
        MediaMetadataFields.Title | MediaMetadataFields.Artist | MediaMetadataFields.Album | MediaMetadataFields.Artwork;

    public MediaAction Actions => MediaAction.Play | MediaAction.Pause | MediaAction.Stop |
        MediaAction.Seek | MediaAction.Next | MediaAction.Previous;

    private string Track => _playback?.State is null or AudioPlaybackState.Empty
        ? "/org/mpris/MediaPlayer2/TrackList/NoTrack" : $"/org/mpris/MediaPlayer2/track{_item}";

    internal static async ValueTask<IMediaSession> OpenAsync(TimeProvider time, LinuxBusPoll poll,
        Action<MediaAction, TimeSpan, long> receive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var opened = DbusClient.CreateSession(time);
        if (!opened.IsSuccess) { throw new AudioUnavailableException("The Linux media bus could not connect.", opened.Error); }
        var bus = opened.Value;
        var session = new LinuxMediaSession(bus, poll, receive);
        bool accepted = false;
        try
        {
            poll.Add(bus);
            bus.MethodCall = session.OnMethodCall;
            var call = DbusMessage.CreateCall("org.freedesktop.DBus\0"u8, "/org/freedesktop/DBus\0"u8,
                "org.freedesktop.DBus\0"u8, "RequestName\0"u8);
            if (!call.IsSuccess) { throw new AudioUnavailableException("Cannot request the media bus name.", call.Error); }
            using var request = call.Value;
            var writer = request.Append();
            string suffix = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            if (!writer.String($"org.mpris.MediaPlayer2.SoloUI.instance{suffix}") || !writer.UInt32(4))
            {
                throw new AudioUnavailableException("Cannot construct the media bus registration.");
            }
            var queued = bus.Queue(request, TimeSpan.FromSeconds(3));
            if (!queued.IsSuccess) { throw new AudioUnavailableException("Cannot queue the media bus registration.", queued.Error); }
            var result = await queued.Value.Completion;
            if (!result.IsSuccess) { throw new AudioUnavailableException("The Linux desktop refused media registration.", result.Error); }
            using var reply = result.Value;
            cancellationToken.ThrowIfCancellationRequested();
            var reader = reply.Read();
            if (!reader.TryUInt32(out uint owned) || owned != 1)
            {
                throw new AudioUnavailableException("The Linux media bus name is occupied.");
            }
            accepted = true;
            return session;
        }
        finally { if (!accepted) { session.Dispose(); } }
    }

    public void Update(AudioPlayback playback, AudioMetadata? metadata, long item, MediaAction actions, bool discontinuity)
    {
        if (_disposed) { return; }
        bool changedItem = item != _item;
        bool changedState = playback.State != _playback?.State || playback.CanSeek != _playback.CanSeek || _actions != actions;
        _playback = playback;
        _metadata = metadata;
        _item = item;
        _actions = actions;
        if (changedItem || changedState) { SendPropertiesChanged(); }
        if (discontinuity && playback.CanSeek)
        {
            using var signal = DbusMessage.CreateSignal(_path, _player, "Seeked");
            if (signal is not null)
            {
                var writer = signal.Append();
                if (writer.Int64(playback.Position.Ticks / 10)) { _ = bus.Send(signal); }
            }
        }
    }

    private void OnMethodCall(DbusMessage message)
    {
        if (_disposed || message.Path != _path) { return; }
        using var reply = message.CreateReply();
        if (reply is null) { return; }
        var reader = message.Read();
        var writer = reply.Append();
        bool valid = message.Interface switch
        {
            _properties => ReadPropertyCall(message.Member, ref reader, ref writer),
            _player => InvokeCommand(message.Member, ref reader),
            _root => message.Member is "Raise" or "Quit",
            "org.freedesktop.DBus.Peer" => message.Member == "Ping",
            "org.freedesktop.DBus.Introspectable" => message.Member == "Introspect" && writer.String(_description),
            _ => false,
        };
        if (valid) { _ = bus.Send(reply); }
        else
        {
            using var error = message.CreateMethodError();
            if (error is not null) { _ = bus.Send(error); }
        }
    }

    private bool InvokeCommand(string? command, ref DbusReader reader)
    {
        var action = command switch
        {
            "Play" => MediaAction.Play,
            "Pause" => MediaAction.Pause,
            "PlayPause" => _playback?.State == AudioPlaybackState.Playing ? MediaAction.Pause : MediaAction.Play,
            "Stop" => MediaAction.Stop,
            "Next" => MediaAction.Next,
            "Previous" => MediaAction.Previous,
            "Seek" or "SetPosition" => MediaAction.Seek,
            _ => MediaAction.None,
        };
        if (action == MediaAction.None) { return false; }
        if (!Can(action)) { return true; }
        TimeSpan position = TimeSpan.Zero;
        if (action == MediaAction.Seek)
        {
            if (command == "SetPosition" && (!reader.TryString(out string path) || path != Track)) { return true; }
            if (!reader.TryInt64(out long offset)) { return false; }
            long basis = command == "Seek" ? (_playback?.Position.Ticks ?? 0) / 10 : 0;
            const long maximum = long.MaxValue / 10;
            position = TimeSpan.FromTicks(Math.Clamp(Math.Clamp(offset, -maximum, maximum) + basis, 0, maximum) * 10);
        }
        receive(action, position, _item);
        return true;
    }

    private bool Can(MediaAction action) => (_actions & action) != 0 &&
        _playback is { State: not AudioPlaybackState.Empty } playback &&
        (action != MediaAction.Seek || playback.CanSeek);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        bus.MethodCall = null;
        poll.Remove(bus);
        bus.Dispose();
    }
}
