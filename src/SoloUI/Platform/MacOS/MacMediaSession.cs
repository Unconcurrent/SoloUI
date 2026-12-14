using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SoloUI.Audio;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacServices : IMediaSessionProvider
{
    public IMediaSessionProvider MediaSession => this;

    ValueTask<IMediaSession> IMediaSessionProvider.OpenAsync(Window? owner, Action<MediaAction, TimeSpan, long> receive,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new(MacMediaSession.Open(receive));
    }
}

internal sealed unsafe class MacMediaSession(Action<MediaAction, TimeSpan, long> receive) : IMediaSession
{
    private static readonly ConcurrentDictionary<nint, MacMediaSession> _receivers = new();
    private static readonly (MediaAction Action, string Command, string Selector)[] _commands =
    [
        (MediaAction.Play, "playCommand", "soloPlay:"),
        (MediaAction.Pause, "pauseCommand", "soloPause:"),
        (MediaAction.Stop, "stopCommand", "soloStop:"),
        (MediaAction.Seek, "changePlaybackPositionCommand", "soloSeek:"),
        (MediaAction.Next, "nextTrackCommand", "soloNext:"),
        (MediaAction.Previous, "previousTrackCommand", "soloPrevious:"),
    ];
    private static nint _framework;
    private static nint _receiverClass;
    private readonly nint[] _nativeCommands = new nint[_commands.Length];
    private readonly Action<MediaAction, TimeSpan, long> _receive = receive;
    private nint _target;
    private nint _nowPlaying;
    private long _item;
    private int _enabled;

    public MediaAction Actions { get; private set; }
    public MediaMetadataFields MetadataFields => MediaMetadataFields.Title | MediaMetadataFields.Artist | MediaMetadataFields.Album;

    internal static MacMediaSession Open(Action<MediaAction, TimeSpan, long> receive)
    {
        var session = new MacMediaSession(receive);
        try
        {
            session.Register();
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void Register()
    {
        using var pool = new MacAutoreleasePool();
        if (_framework == 0 && !NativeLibrary.TryLoad("/System/Library/Frameworks/MediaPlayer.framework/MediaPlayer", out _framework))
        {
            throw new AudioUnavailableException("The macOS MediaPlayer framework is unavailable.");
        }
        nint center = Get(Class("MPRemoteCommandCenter"), Selector("sharedCommandCenter"));
        _nowPlaying = Get(Class("MPNowPlayingInfoCenter"), Selector("defaultCenter"));
        if (center == 0 || _nowPlaying == 0) { throw new AudioUnavailableException("The macOS media service is unavailable."); }
        _receiverClass = _receiverClass == 0 ? CreateReceiverClass() : _receiverClass;
        _target = Get(Get(_receiverClass, Selector("alloc")), Selector("init"));
        if (_target == 0) { throw new AudioUnavailableException("Cannot allocate a macOS media command receiver."); }
        _receivers[_target] = this;
        for (int i = 0; i < _commands.Length; i++)
        {
            var definition = _commands[i];
            nint command = Get(center, Selector(definition.Command));
            if (command == 0) { continue; }
            _nativeCommands[i] = command;
            Send(command, Selector("setEnabled:"), (byte)0);
            Send(command, Selector("addTarget:action:"), _target, Selector(definition.Selector));
            Actions |= definition.Action;
        }
    }

    private static nint CreateReceiverClass()
    {
        var type = AllocateClass(Class("NSObject"), "SoloUIMediaCommandReceiver", 0);
        if (type == 0) { throw new AudioUnavailableException("Cannot register the macOS media receiver type."); }
        foreach (var definition in _commands)
        {
            var implementation = definition.Action == MediaAction.Seek ? &Seek : (delegate* unmanaged<nint, nint, nint, nint>)&Deliver;
            if (AddMethod(type, Selector(definition.Selector), (nint)implementation, "q@:@") == 0)
            {
                DisposeClass(type);
                throw new AudioUnavailableException("Cannot register the macOS media receiver action.");
            }
        }
        RegisterClass(type);
        return type;
    }

    [UnmanagedCallersOnly]
    private static nint Deliver(nint target, nint selector, nint data)
    {
        if (!_receivers.TryGetValue(target, out var session)) { return 200; }
        foreach (var definition in _commands)
        {
            if (selector == Selector(definition.Selector)) { return session.Dispatch(definition.Action, TimeSpan.Zero); }
        }
        return 200;
    }

    [UnmanagedCallersOnly]
    private static nint Seek(nint target, nint selector, nint data)
    {
        if (data == 0 || !_receivers.TryGetValue(target, out var session)) { return 200; }
        double position = Number(data, Selector("positionTime"));
        return double.IsFinite(position) && position >= 0 && position < TimeSpan.MaxValue.TotalSeconds
            ? session.Dispatch(MediaAction.Seek, TimeSpan.FromSeconds(position)) : 200;
    }

    private nint Dispatch(MediaAction action, TimeSpan position)
    {
        if (((MediaAction)Volatile.Read(ref _enabled) & action) == 0) { return 100; }
        _receive(action, position, Volatile.Read(ref _item));
        return 0;
    }

    public void Update(AudioPlayback playback, AudioMetadata? metadata, long item, MediaAction actions, bool discontinuity)
    {
        using var pool = new MacAutoreleasePool();
        bool active = playback.State != AudioPlaybackState.Empty;
        var enabled = active ? actions : MediaAction.None;
        if (!playback.CanSeek) { enabled &= ~MediaAction.Seek; }
        Volatile.Write(ref _item, item);
        if ((MediaAction)Interlocked.Exchange(ref _enabled, (int)enabled) != enabled)
        {
            for (int i = 0; i < _nativeCommands.Length; i++)
            {
                if (_nativeCommands[i] != 0)
                {
                    Send(_nativeCommands[i], Selector("setEnabled:"), (byte)((enabled & _commands[i].Action) != 0 ? 1 : 0));
                }
            }
        }
        nint dictionary = active ? Get(Class("NSMutableDictionary"), Selector("dictionary")) : 0;
        if (dictionary != 0)
        {
            Put(dictionary, "MPMediaItemPropertyTitle", metadata?.Title);
            Put(dictionary, "MPMediaItemPropertyArtist", metadata?.Artist);
            Put(dictionary, "MPMediaItemPropertyAlbumTitle", metadata?.Album);
            Put(dictionary, "MPNowPlayingInfoPropertyElapsedPlaybackTime", playback.Position.TotalSeconds);
            Put(dictionary, "MPNowPlayingInfoPropertyPlaybackRate", playback.State == AudioPlaybackState.Playing ? 1d : 0d);
            if (playback.Duration is { } duration) { Put(dictionary, "MPMediaItemPropertyPlaybackDuration", duration.TotalSeconds); }
        }
        Send(_nowPlaying, Selector("setNowPlayingInfo:"), dictionary);
        var state = playback.State switch
        {
            AudioPlaybackState.Playing => 1,
            AudioPlaybackState.Paused => 2,
            AudioPlaybackState.Empty => 0,
            _ => 3,
        };
        if (Boolean(_nowPlaying, Selector("respondsToSelector:"), Selector("setPlaybackState:")) != 0)
        {
            Send(_nowPlaying, Selector("setPlaybackState:"), (nint)state);
        }
    }

    private static void Put(nint dictionary, string key, string? text)
    {
        if (text is null) { return; }
        using var value = new MacString(text);
        PutValue(dictionary, key, value.Handle);
    }

    private static void Put(nint dictionary, string key, double number) =>
        PutValue(dictionary, key, Get(Class("NSNumber"), Selector("numberWithDouble:"), number));

    private static void PutValue(nint dictionary, string key, nint value)
    {
        if (value != 0 && NativeLibrary.TryGetExport(_framework, key, out nint address) && Marshal.ReadIntPtr(address) is var name &&
            name != 0)
        {
            Send(dictionary, Selector("setObject:forKey:"), value, name);
        }
    }

    public void Dispose()
    {
        using var pool = new MacAutoreleasePool();
        Volatile.Write(ref _enabled, 0);
        nint target = _target;
        _target = 0;
        if (target == 0) { return; }
        _receivers.TryRemove(target, out _);
        for (int i = 0; i < _nativeCommands.Length; i++)
        {
            nint command = _nativeCommands[i];
            if (command == 0) { continue; }
            Send(command, Selector("setEnabled:"), (byte)0);
            Send(command, Selector("removeTarget:action:"), target, Selector(_commands[i].Selector));
        }
        Send(_nowPlaying, Selector("setNowPlayingInfo:"), 0);
        Send(target, Selector("release"));
    }
}
