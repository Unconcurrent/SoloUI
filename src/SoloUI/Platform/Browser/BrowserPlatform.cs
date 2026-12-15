using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlatform : IPlatform
{
    private readonly Dictionary<int, BrowserSurface> _surfaces = [];
    private readonly Queue<Arrival> _arrivals = new(32);
    private readonly BrowserServices _services = new();
    private IPlatformEvents? _events;
    private BrowserWindow? _active;
    private BrowserPopup? _grab;
    private int _rootReservation;
    private int _lastSurface;
    private bool _pumping;
    private bool _disposed;

    internal Application? Application { get; set; }
    public TimeProvider Time => TimeProvider.System;
    public SystemAppearance Appearance { get; private set; }
    public IPlatformServices Services => _services;

    public void Start(IPlatformEvents events)
    {
        Appearance = new(BrowserInterop.IsDark(), Color.Empty);
        _events = events;
    }

    internal Result<Exception> Mount(Window window, string element)
    {
        if (_rootReservation != 0 || window.Host is not null)
        {
            return new(new PlatformException("The browser cannot mount a window that already has a showing."));
        }
        var id = ++_lastSurface;
        if (!BrowserInterop.Reserve(id, element))
        {
            return new(new PlatformException("The browser mount element is missing, empty or already occupied."));
        }
        try
        {
            _rootReservation = id;
            var result = window.Show();
            if (!result.IsSuccess) { return new(result.Error); }
            Pump();
            return default;
        }
        catch (Exception failure)
        {
            var failures = default(CleanupFailures);
            failures.Add(failure);
            if (window.Host is { } host && Application is { } application) { failures.Add(application.RetireHostCapturing(host)); }
            failures.ThrowIfAny();
            throw;
        }
        finally
        {
            _rootReservation = 0;
            if (!_surfaces.ContainsKey(id)) { BrowserInterop.Retire(id); }
        }
    }

    public Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events)
    {
        var owner = options.Owner as BrowserWindow;
        var id = owner is null ? _rootReservation : ++_lastSurface;
        if (id == 0 || (options.Owner is not null && owner is null) || (owner?.Disposed ?? false))
        {
            return new(new PlatformException("Mount browser windows into an element or show them with a mounted owner."));
        }
        if (owner is null) { _rootReservation = 0; }
        else if (!BrowserInterop.Attach(id, owner.Desktop.Id, popup: false, acceptsInput: true))
        {
            return new(new PlatformException("The owner no longer has a browser mount."));
        }
        var window = new BrowserWindow(this, id, owner, options, events);
        _surfaces.Add(id, window);
        return new(window);
    }

    public Result<IPlatformPopup, PlatformException> CreatePopup(IPlatformSurface owner, in PopupPlacement placement,
        InputOrigin origin, ISurfaceEvents events)
    {
        if (owner is not BrowserSurface { Disposed: false } anchor || placement.GrabsInput && !CanGrab(anchor, origin))
        {
            return new(new PlatformException("The popup needs a mounted owner and live input for a grab."));
        }
        var id = ++_lastSurface;
        if (!BrowserInterop.Attach(id, anchor.Id, popup: true, placement.AcceptsInput))
        {
            return new(new PlatformException("The popup owner no longer has a browser mount."));
        }
        var popup = new BrowserPopup(this, id, anchor, events);
        _surfaces.Add(id, popup);
        if (placement.GrabsInput) { _grab = popup; }
        popup.Reposition(placement);
        return new(popup);
    }

    internal BrowserSurface? Find(int id) => _surfaces.GetValueOrDefault(id);

    internal void Resize(BrowserWindow window, SizeF size, float scale)
    {
        window.Configure(size, scale);
        foreach (var surface in _surfaces.Values)
        {
            if (surface is BrowserPopup popup && popup.Window == window) { popup.Reposition(); }
        }
    }

    internal void Retire(BrowserSurface surface)
    {
        if (surface is BrowserWindow window) { window.Placement?.Dispose(); }
        RetireTextDrag(surface);
        _surfaces.Remove(surface.Id);
        if (_active == surface) { _active = null; }
        if (_grab == surface) { _grab = surface.Owner as BrowserPopup; }
        if (_composition.Surface == surface || _composition.Target == surface) { _composition = default; }
        if (_clipboardKey is { } key && (key.Source == surface || key.Recipient.Host == surface.Events)) { _clipboardKey = null; }
        for (var index = 0; index < _origins.Length; index++)
        {
            if (_origins[index].Surface == surface) { _origins[index] = default; }
        }
        BrowserInterop.Retire(surface.Id);
        surface.Owner?.Descriptions?.Refresh();
    }

    public void Wait(long deadline)
    {
        if (_events is not { } events) { return; }
        for (var count = _arrivals.Count; count > 0; count--)
        {
            _arrivals.Dequeue().Deliver(events);
        }
    }

    public void Wake()
    {
        if (!_disposed && _events is not null) { BrowserInterop.Schedule(0); }
    }

    internal bool Pumping => _pumping;

    internal void Pump()
    {
        if (_pumping || _disposed || Application is not { } app) { return; }
        _pumping = true;
        try
        {
            // Timers that become due during a slow frame belong to the next browser turn.
            // Otherwise a repeating timer can prevent delivery of its own pointer-up.
            app.RunHostedUntilIdle(_hasPending ??= HasPending, app.Timestamp);
            foreach (var surface in _surfaces.Values) { surface.FinishPresentation(); }
            // A single input can change focus, layout and the frame. Publish only its final accessible state.
            foreach (var surface in _surfaces.Values) { surface.Descriptions?.Flush(); }
            if (!_disposed && app.Timers.NextDeadline is var deadline && deadline != long.MaxValue)
            {
                BrowserInterop.Schedule(Math.Clamp(Time.GetElapsedTime(Time.GetTimestamp(), deadline).TotalMilliseconds, 0, int.MaxValue));
            }
        }
        finally { _pumping = false; }
    }

    private Func<bool>? _hasPending;

    private bool HasPending() => _arrivals.Count != 0;

    internal void Enqueue(in Arrival arrival)
    {
        _arrivals.Enqueue(arrival);
        if (!_pumping) { Wake(); }
    }

    internal void SetAppearance(bool dark)
    {
        var appearance = new SystemAppearance(dark, Color.Empty);
        if (appearance == Appearance) { return; }
        Appearance = appearance;
        Enqueue(new(EventKind.Appearance) { Appearance = appearance });
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (BrowserInterop.Current == this) { BrowserInterop.Current = null; }
        var failures = default(CleanupFailures);
        while (_surfaces.Count != 0) { failures.Capture(_surfaces.Values.First(), static surface => surface.Dispose()); }
        _arrivals.Clear();
        _events = null;
        failures.Capture(BrowserInterop.Detach, static detach => detach());
        failures.ThrowIfAny();
    }
}
