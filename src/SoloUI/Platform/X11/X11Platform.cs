using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Platform : IPlatform
{
    private readonly Dictionary<uint, X11Surface> _surfaces = [];
    private readonly byte _shmEvent;
    private readonly X11BackendOptions _options;
    private IPlatformEvents? _events;
    private PlatformException? _failure;
    private bool _failureReported;
    private bool _recorded;
    private bool _disposed;

    private X11Platform(X11Desktop desktop, IPlatformServices services, SystemAppearance appearance,
        uint cursorFormat, byte sharedMemoryEvent, X11BackendOptions options)
    {
        Desktop = desktop;
        Services = services;
        Appearance = appearance;
        _shmEvent = sharedMemoryEvent;
        _options = options;
        Cursors = new(this, cursorFormat);
        Drag = new(this);
        desktop.NativeEvent = Dispatch;
        desktop.OutputsChanged = RefreshGeometry;
        desktop.Backdrop.Changed = BackdropChanged;
        desktop.PumpInteractions = PumpInteractions;
        desktop.InteractionDeadline = () => Math.Min(Drag.Deadline, Desktop.InputMethod?.Deadline ?? long.MaxValue);
    }

    internal X11Desktop Desktop { get; }
    internal ClientCaptionStyle CaptionStyle { get; } = LinuxCaptionPreferences.Read();
    internal X11Origins Origins { get; } = new();
    internal X11Cursors Cursors { get; }
    internal X11DragCoordinator Drag { get; }
    internal bool SharedPixels => _shmEvent != 0;
    internal Dictionary<uint, X11Surface>.ValueCollection Surfaces => _surfaces.Values;

    public TimeProvider Time => Desktop.Time;
    public SystemAppearance Appearance { get; private set; }
    public IPlatformServices Services { get; }

    internal static Result<X11Platform, PlatformException> Create(IPlatformServices services, SystemAppearance appearance,
        X11BackendOptions options = X11BackendOptions.None)
    {
        var created = X11Desktop.Create(TimeProvider.System, options);
        if (!created.IsSuccess) { return new(created.Error); }
        var desktop = created.Value;
        bool transferred = false;
        try
        {
            var format = X11CursorImage.FindFormat(desktop.Connection);
            if (!format.IsSuccess) { return new(format.Error); }
            byte shared = (options & X11BackendOptions.NoSharedMemory) == 0 ? FindSharedMemoryEvent(desktop.Connection) : (byte)0;
            var platform = new X11Platform(desktop, services, appearance, format.Value, shared, options);
            transferred = true;
            return new(platform);
        }
        catch (DllNotFoundException error) { return new(new PlatformException("An X11 client library is unavailable.", error)); }
        catch (EntryPointNotFoundException error) { return new(new PlatformException("An X11 client library is incompatible.", error)); }
        finally { if (!transferred) { desktop.Dispose(); } }
    }

    public void Start(IPlatformEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_events is not null) { throw new InvalidOperationException("The X11 platform is already running."); }
        _events = events;
        if ((_options & X11BackendOptions.NoInputMethod) == 0) { Desktop.InputMethod = X11Ime.TryCreate(this); }
        if (Services is LinuxServices linux) { linux.Attach(Desktop, Appearance); }
    }

    public void Wait(long deadline)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var events = _events ?? throw new InvalidOperationException("The X11 platform has not started.");
        _recorded = false;
        if (_failure is null)
        {
            Drag.FlushStatus();
            var linux = Services as LinuxServices;
            linux?.InitializePortal();
            // A service queued during the managed turn may be ready immediately and have no native deadline.
            PumpServices(linux, events);
            EmitPending();
            UpdateInputMethod();
            long available = Math.Min(deadline, linux?.Deadline ?? long.MaxValue);
            var waited = Desktop.Wait(_recorded ? Time.GetTimestamp() : available);
            if (!waited.IsSuccess) { ReportFailure(waited.Error); }
            if (_failure is null)
            {
                PumpServices(linux, events);
                EmitPending();
                Cursors.Apply();
            }
        }

        if (!_failureReported && _failure is { } failure)
        {
            _failureReported = true;
            events.ConnectionLost(failure);
        }
    }

    private void PumpServices(LinuxServices? services, IPlatformEvents events)
    {
        services?.Pump();
        if (services is not null && services.TakeAppearance(out var appearance) && appearance != Appearance)
        {
            Appearance = appearance;
            RecordEvent();
            events.AppearanceChanged(appearance);
        }
    }

    public void Wake() => Desktop.Wake.Wake();

    public Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _failure is { } failure ? new(failure) : X11Window.Create(this, options, events);
    }

    internal void Register(X11Surface surface)
    {
        _surfaces.Add(surface.Window, surface);
        (Services as LinuxServices)?.RegisterAccessibility(surface);
        surface.OfferXdnd();
    }

    internal void Unregister(X11Surface surface)
    {
        if (_surfaces.TryGetValue(surface.Window, out var current) && ReferenceEquals(current, surface))
        {
            _surfaces.Remove(surface.Window);
            (Services as LinuxServices)?.UnregisterAccessibility(surface);
            ForgetInput(surface);
            ForgetTouch(surface);
            Drag.Retire(surface);
        }
    }

    internal IEnumerable<X11Surface> ChildrenOf(X11Surface owner) =>
        _surfaces.Values.Where(surface => ReferenceEquals(surface.Owner, owner)).ToArray();

    internal X11Surface? FindSurface(uint window) => _surfaces.GetValueOrDefault(window);

    internal void RecordEvent() => _recorded = true;

    private void BackdropChanged()
    {
        RecordEvent();
        foreach (var surface in _surfaces.Values)
        {
            if (surface is X11Window window) { window.Events.BackdropChanged(); }
        }
    }

    internal void ReportFailure(PlatformException error) => _failure ??= error;

    private bool PumpInteractions()
    {
        bool progressed = Drag.Pump();
        foreach (var surface in _surfaces.Values)
        {
            if (surface is X11Window window) { progressed |= window.PumpState(); }
        }
        return progressed;
    }

    private void EmitPending()
    {
        foreach (var surface in _surfaces.Values) { surface.EmitPending(); }
    }

    private void Dispatch(nint nativeEvent)
    {
        if (_failure is not null) { return; }
        byte* data = (byte*)nativeEvent;
        byte kind = (byte)(data[0] & 0x7f);
        if (kind == 0) { ReportFailure(X11Connection.ProtocolFailure(nativeEvent)); return; }
        Drag.NativeEvent(nativeEvent);
        if (kind == 35)
        {
            DispatchInput(nativeEvent);
            return;
        }

        uint window = kind switch
        {
            12 or 28 or 33 => *(uint*)(data + 4),
            17 or 18 or 19 or 22 => *(uint*)(data + 8),
            _ => 0,
        };
        if (_shmEvent != 0 && kind == _shmEvent)
        {
            FindSurface(*(uint*)(data + 4))?.CompletePixels(*(uint*)(data + 12));
        }
        else if (window != 0 && FindSurface(window) is { } surface)
        {
            surface.NativeEvent(kind, nativeEvent);
        }
    }

    internal void SendMessage(uint destination, string message, uint first, uint second = 0, uint third = 0,
        uint fourth = 0, uint fifth = 0)
        => _ = SendClientMessage(destination, destination, message, first, second, third, fourth, fifth);

    internal Result<PlatformException> SendClientMessage(uint receiver, uint window, string message, uint first,
        uint second = 0, uint third = 0, uint fourth = 0, uint fifth = 0)
        => SendClientMessage(receiver, window, message, out _, first, second, third, fourth, fifth);

    internal Result<PlatformException> SendClientMessage(uint receiver, uint window, string message, out uint sequence,
        uint first, uint second = 0, uint third = 0, uint fourth = 0, uint fifth = 0)
    {
        sequence = 0;
        if (receiver == 0) { return new(new PlatformException("The X11 peer has retired.")); }
        Span<byte> bytes = stackalloc byte[32];
        bytes.Clear();
        bytes[0] = 33;
        bytes[1] = 32;
        var connection = Desktop.Connection;
        fixed (byte* pointer = bytes)
        {
            *(uint*)(pointer + 4) = window;
            *(uint*)(pointer + 8) = Desktop.Atoms[message];
            *(uint*)(pointer + 12) = first;
            *(uint*)(pointer + 16) = second;
            *(uint*)(pointer + 20) = third;
            *(uint*)(pointer + 24) = fourth;
            *(uint*)(pointer + 28) = fifth;
            // A peer window can legitimately close between negotiation and SendEvent.
            var request = XcbWindowNative.SendEventChecked(connection.Handle, 0, receiver, 0, pointer);
            sequence = request.Sequence;
            return connection.Check(request);
        }
    }

    private void RefreshGeometry()
    {
        foreach (var surface in _surfaces.Values)
        {
            if (surface is X11Window window) { window.UpdateMonitorGeometry(); }
        }
    }

    private static byte FindSharedMemoryEvent(X11Connection connection)
    {
        var extension = X11Extensions.Require(connection, "MIT-SHM");
        if (!extension.IsSuccess) { return 0; }
        nint reply = XcbShmNative.VersionReply(connection.Handle, XcbShmNative.Version(connection.Handle), out nint error);
        try
        {
            if (error != 0 || reply == 0) { return 0; }
            var version = (ushort*)reply;
            return version[4] > 1 || version[4] == 1 && version[5] >= 2 ? extension.Value.FirstEvent : (byte)0;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        var failures = default(CleanupFailures);
        foreach (var surface in _surfaces.Values.ToArray()) { failures.Capture(surface, static current => current.Dispose()); }
        failures.Capture(Drag, static drag => drag.Dispose());
        failures.Capture(Cursors, static cursors => cursors.Dispose());
        if (Services is IDisposable services) { failures.Capture(services, static owner => owner.Dispose()); }
        if (Desktop.InputMethod is { } ime) { failures.Capture(ime, static input => input.Dispose()); }
        Desktop.InputMethod = null;
        failures.Capture(Desktop, static desktop => desktop.Dispose());
        failures.ThrowIfAny();
    }
}
