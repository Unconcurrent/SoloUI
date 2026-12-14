using System.Runtime.InteropServices;
using SoloUI.Audio;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsServices : IMediaSessionProvider
{
    public IMediaSessionProvider MediaSession => this;

    ValueTask<IMediaSession> IMediaSessionProvider.OpenAsync(Window? owner, Action<MediaAction, TimeSpan, long> receive,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (owner?.Host?.Native is not WindowsWindow window || window.Handle == 0)
        {
            throw new AudioUnavailableException("Windows media controls require a live owning window.");
        }
        return new(WindowsMediaSession.Open(window.Handle, receive));
    }
}

internal sealed unsafe partial class WindowsMediaSession(Action<MediaAction, TimeSpan, long> receive) : IMediaSession
{
    private const string _className = "Windows.Media.SystemMediaTransportControls";
    private nint _session;
    private nint _display;
    private nint _timelineSession;
    private nint _timeline;
    private long? _buttonsToken;
    private long? _seekToken;
    private long _item;
    private long _displayedItem = -1;
    private int _enabled;
    private int _status = -1;

    public MediaAction Actions { get; private set; }
    public MediaMetadataFields MetadataFields =>
        MediaMetadataFields.Title | MediaMetadataFields.Artist | MediaMetadataFields.Album | MediaMetadataFields.Artwork;

    internal static WindowsMediaSession Open(nint window, Action<MediaAction, TimeSpan, long> receive)
    {
        var media = new WindowsMediaSession(receive);
        try
        {
            media.OpenForWindow(window);
            return media;
        }
        catch
        {
            media.Dispose();
            throw;
        }
    }

    private void OpenForWindow(nint window)
    {
        using var name = new WindowsString(_className);
        Guid interop = new("DDB0472D-C911-4A1F-86D9-DC3D71A95F5A");
        Check(GetActivationFactory(name.Handle, in interop, out nint factory), "Find Windows transport controls");
        try
        {
            Guid type = new("99FA3FF4-1742-42A6-902E-087D41F965EC");
            nint session = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)WindowsCom.Method(factory, 6))
                (factory, window, &type, &session), "Open Windows transport controls");
            _session = session;
            _display = GetObject(session, 8);
            _buttonsToken = Subscribe(session, 32, seek: false);
            Actions = MediaAction.Play | MediaAction.Pause | MediaAction.Stop | MediaAction.Next | MediaAction.Previous;
            if (WindowsCom.Query(session, new Guid("EA98D2F6-7F3C-4AF2-A586-72889808EFB1"), out _timelineSession) >= 0)
            {
                using var timelineName = new WindowsString("Windows.Media.SystemMediaTransportControlsTimelineProperties");
                if (ActivateInstance(timelineName.Handle, out nint instance) >= 0)
                {
                    try
                    {
                        if (WindowsCom.Query(instance, new Guid("5125316A-C3A2-475B-8507-93534DC88F15"), out _timeline) >= 0)
                        {
                            _seekToken = Subscribe(_timelineSession, 13, seek: true);
                            Actions |= MediaAction.Seek;
                        }
                    }
                    finally { WindowsCom.Release(instance); }
                }
            }
        }
        finally { WindowsCom.Release(factory); }
    }

    private long Subscribe(nint target, int slot, bool seek)
    {
        nint handler = MakeHandler(this, seek);
        try
        {
            long token = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)WindowsCom.Method(target, slot))
                (target, handler, &token), "Subscribe to Windows media commands");
            return token;
        }
        finally { WindowsCom.Release(handler); }
    }

    public void Update(AudioPlayback playback, AudioMetadata? metadata, long item, MediaAction actions, bool discontinuity)
    {
        if (_session == 0) { return; }
        Volatile.Write(ref _item, item);
        bool active = playback.State != AudioPlaybackState.Empty;
        var enabled = active ? actions : MediaAction.None;
        if (!playback.CanSeek) { enabled &= ~MediaAction.Seek; }
        int status = playback.State switch
        {
            AudioPlaybackState.Empty => 0,
            AudioPlaybackState.Playing => 3,
            AudioPlaybackState.Paused => 4,
            _ => 2,
        };
        if (status != _status)
        {
            _status = status;
            SetValue(_session, 11, active);
            SetEnum(_session, 7, status);
        }
        if ((MediaAction)Interlocked.Exchange(ref _enabled, (int)enabled) != enabled)
        {
            SetValue(_session, 13, (enabled & MediaAction.Play) != 0);
            SetValue(_session, 15, (enabled & MediaAction.Stop) != 0);
            SetValue(_session, 17, (enabled & MediaAction.Pause) != 0);
            SetValue(_session, 25, (enabled & MediaAction.Previous) != 0);
            SetValue(_session, 27, (enabled & MediaAction.Next) != 0);
        }
        if (item != _displayedItem)
        {
            _displayedItem = item;
            SetMetadata(active, metadata);
        }
        if (_timeline != 0) { SetTimeline(playback); }
    }

    private void SetMetadata(bool active, AudioMetadata? metadata)
    {
        _ = ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(_display, 16))(_display);
        if (active)
        {
            SetEnum(_display, 7, 1);
            nint music = GetObject(_display, 12);
            try
            {
                SetText(music, 7, metadata?.Title);
                SetText(music, 11, metadata?.Artist);
                if (metadata?.Artwork is { } artwork) { SetArtwork(artwork); }
                if (WindowsCom.Query(music, new Guid("00368462-97D3-44B9-B00F-008AFCEFAF18"), out nint album) >= 0)
                {
                    try { SetText(album, 7, metadata?.Album); }
                    finally { WindowsCom.Release(album); }
                }
            }
            finally { WindowsCom.Release(music); }
        }
        _ = ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(_display, 17))(_display);
    }

    private void SetArtwork(Uri artwork)
    {
        using var referenceName = new WindowsString("Windows.Storage.Streams.RandomAccessStreamReference");
        Guid referenceType = new("857309DC-3FBF-4E7D-986F-ef3b1a07a964");
        if (GetActivationFactory(referenceName.Handle, in referenceType, out nint factory) < 0) { return; }
        nint source = 0;
        nint reference = 0;
        try
        {
            int slot;
            if (artwork.IsFile)
            {
                Guid streamType = new("905A0FE1-BC53-11DF-8C49-001E4FC686DA");
                if (OpenArtworkFile(artwork.LocalPath, 0, in streamType, out source) < 0) { return; }
                slot = 8;
            }
            else
            {
                source = ArtworkUri(artwork);
                if (source == 0) { return; }
                slot = 7;
            }
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)WindowsCom.Method(factory, slot))
                (factory, source, &reference) < 0) { return; }
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(_display, 11))(_display, reference);
        }
        finally
        {
            WindowsCom.Release(reference);
            WindowsCom.Release(source);
            WindowsCom.Release(factory);
        }
    }

    private static nint ArtworkUri(Uri artwork)
    {
        using var uriName = new WindowsString("Windows.Foundation.Uri");
        Guid uriType = new("44A9796F-723E-4FDF-A218-033E75B0C084");
        if (GetActivationFactory(uriName.Handle, in uriType, out nint factory) < 0) { return 0; }
        nint uri = 0;
        try
        {
            using var text = new WindowsString(artwork.AbsoluteUri);
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)WindowsCom.Method(factory, 6))
                (factory, text.Handle, &uri) >= 0) { return uri; }
        }
        finally { WindowsCom.Release(factory); }
        WindowsCom.Release(uri);
        return 0;
    }

    private void SetTimeline(AudioPlayback playback)
    {
        long duration = playback.Duration?.Ticks ?? 0;
        SetTime(_timeline, 7, 0);
        SetTime(_timeline, 9, duration);
        SetTime(_timeline, 11, 0);
        SetTime(_timeline, 13, playback.CanSeek ? duration : 0);
        SetTime(_timeline, 15, Math.Min(playback.Position.Ticks, duration));
        _ = ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(_timelineSession, 12))(_timelineSession, _timeline);
    }

    private void Deliver(nint args, bool seek)
    {
        if (args == 0) { return; }
        TimeSpan position = TimeSpan.Zero;
        MediaAction action;
        if (seek)
        {
            long ticks = 0;
            if (((delegate* unmanaged[Stdcall]<nint, long*, int>)WindowsCom.Method(args, 6))(args, &ticks) < 0 || ticks < 0) { return; }
            action = MediaAction.Seek;
            position = TimeSpan.FromTicks(ticks);
        }
        else
        {
            int button = 0;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)WindowsCom.Method(args, 6))(args, &button) < 0) { return; }
            action = button switch
            {
                0 => MediaAction.Play,
                1 => MediaAction.Pause,
                2 => MediaAction.Stop,
                6 => MediaAction.Next,
                7 => MediaAction.Previous,
                _ => MediaAction.None,
            };
        }
        if (((MediaAction)Volatile.Read(ref _enabled) & action) != 0)
        {
            receive(action, position, Volatile.Read(ref _item));
        }
    }

    public void Dispose()
    {
        Volatile.Write(ref _enabled, 0);
        if (_seekToken is long seek && _timelineSession != 0) { Unsubscribe(_timelineSession, 14, seek); }
        if (_buttonsToken is long button && _session != 0) { Unsubscribe(_session, 33, button); }
        if (_session != 0)
        {
            SetValue(_session, 11, false);
            SetEnum(_session, 7, 0);
            if (_display != 0) { SetMetadata(false, null); }
        }
        WindowsCom.Release(_timeline);
        WindowsCom.Release(_timelineSession);
        WindowsCom.Release(_display);
        WindowsCom.Release(_session);
        _timeline = _timelineSession = _display = _session = 0;
    }

    private static void Unsubscribe(nint target, int slot, long token) =>
        _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)WindowsCom.Method(target, slot))(target, token);

    private static nint GetObject(nint instance, int slot)
    {
        nint value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(instance, slot))(instance, &value),
            "Read Windows media properties");
        return value;
    }

    private static void SetValue(nint instance, int slot, bool value) =>
        _ = ((delegate* unmanaged[Stdcall]<nint, byte, int>)WindowsCom.Method(instance, slot))(instance, value ? (byte)1 : (byte)0);

    private static void SetEnum(nint instance, int slot, int value) =>
        _ = ((delegate* unmanaged[Stdcall]<nint, int, int>)WindowsCom.Method(instance, slot))(instance, value);

    private static void SetTime(nint instance, int slot, long ticks) =>
        _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)WindowsCom.Method(instance, slot))(instance, ticks);

    private static void SetText(nint instance, int slot, string? value)
    {
        using var text = new WindowsString(value ?? "");
        _ = ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(instance, slot))(instance, text.Handle);
    }

    private static void Check(int result, string operation)
    {
        if (result < 0) { throw new AudioUnavailableException(operation, WindowsCom.Error(operation, result)); }
    }

    private readonly struct WindowsString : IDisposable
    {
        internal WindowsString(string value)
        {
            Check(CreateString(value, (uint)value.Length, out nint handle), "Create Windows media string");
            Handle = handle;
        }
        internal nint Handle { get; }
        public void Dispose() => _ = DeleteString(Handle);
    }

    [LibraryImport("combase.dll", EntryPoint = "WindowsCreateString", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CreateString(string source, uint length, out nint handle);
    [LibraryImport("combase.dll", EntryPoint = "WindowsDeleteString")]
    private static partial int DeleteString(nint handle);
    [LibraryImport("combase.dll", EntryPoint = "RoGetActivationFactory")]
    private static partial int GetActivationFactory(nint name, in Guid iid, out nint factory);
    [LibraryImport("combase.dll", EntryPoint = "RoActivateInstance")]
    private static partial int ActivateInstance(nint name, out nint instance);
    [LibraryImport("shcore.dll", EntryPoint = "CreateRandomAccessStreamOnFile", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int OpenArtworkFile(string path, uint mode, in Guid iid, out nint stream);
}
