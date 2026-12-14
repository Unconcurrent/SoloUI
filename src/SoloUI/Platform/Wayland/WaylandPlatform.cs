using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed partial class WaylandPlatform : IPlatform
{
    private readonly List<WaylandSurfaceAdapter> _surfaces = [];
    private readonly List<WaylandSurfaceAdapter> _retired = [];
    private readonly List<WaylandPopupAdapter> _popupStack = [];
    private readonly List<WaylandActivation> _activations = [];
    private readonly WaylandSeatCursors _cursors;
    private IPlatformEvents? _events;
    private PlatformException? _failure;
    private long _eventGeneration;
    private bool _reportedFailure;
    private bool _disposed;
    private bool _servicesStarted;

    private WaylandPlatform(WaylandDesktop desktop, IPlatformServices services, SystemAppearance appearance)
    {
        Desktop = desktop;
        Services = services;
        Appearance = appearance;
        _cursors = new(desktop, _surfaces);
        desktop.OutputsChanged = OutputsChanged;
        desktop.BackdropChanged = BackdropChanged;
    }

    internal WaylandDesktop Desktop { get; }
    internal ClientCaptionStyle CaptionStyle { get; } = LinuxCaptionPreferences.Read();

    public TimeProvider Time => Desktop.Time;

    public TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(Desktop.Preferences.DoubleClickMilliseconds);

    public float DragThreshold => Desktop.Preferences.DragDistance;

    public SystemAppearance Appearance { get; private set; }

    public IPlatformServices Services { get; }

    // The service owner supplies real services/appearance. This does not install
    // an incomplete backend into the public Application runtime factory.
    internal static Result<WaylandPlatform, PlatformException> Create(IPlatformServices services,
        SystemAppearance appearance, WaylandBackendOptions options = WaylandBackendOptions.None)
    {
        ArgumentNullException.ThrowIfNull(services);
        var created = WaylandDesktop.Create(TimeProvider.System, options);
        return created.IsSuccess ? new(new WaylandPlatform(created.Value, services, appearance)) : new(created.Error);
    }

    public void Start(IPlatformEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_events is not null)
        {
            throw new InvalidOperationException("The Wayland platform already started.");
        }

        if (Services is LinuxServices services)
        {
            services.Attach(Desktop, Appearance);
        }

        _events = events;
    }

    public void Wait(long deadline)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IPlatformEvents events = _events ?? throw new InvalidOperationException("The Wayland platform has not started.");
        long before = _eventGeneration;
        InitializeServices();
        PumpServices(events);

        EmitPending();
        if (_failure is null)
        {
            long nativeDeadline = Math.Min(Math.Min(deadline, _cursors.Deadline),
                (Services as LinuxServices)?.Deadline ?? long.MaxValue);
            foreach (WaylandSeat seat in Desktop.Seats)
            {
                nativeDeadline = Math.Min(nativeDeadline, seat.Deadline);
            }

            foreach (var activation in _activations) { nativeDeadline = Math.Min(nativeDeadline, activation.Deadline); }

            if (_eventGeneration != before)
            {
                nativeDeadline = Time.GetTimestamp();
            }

            var waited = Desktop.Wait(nativeDeadline);
            if (!waited.IsSuccess)
            {
                ReportFailure(waited.Error);
            }
            else
            {
                PumpServices(events);
            }

            EmitPending();
        }

        if (!_reportedFailure && _failure is { } failure)
        {
            _reportedFailure = true;
            events.ConnectionLost(failure);
        }
    }

    private void PumpServices(IPlatformEvents events)
    {
        if (Services is LinuxServices services)
        {
            services.Pump();
            if (services.TakeAppearance(out var appearance) && appearance != Appearance)
            {
                Appearance = appearance;
                RecordEvent();
                events.AppearanceChanged(appearance);
            }
        }
    }

    public void Wake() => Desktop.Wake.Wake();

    public Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(events);
        if (_failure is { } failure)
        {
            return new(failure);
        }

        return WaylandWindowAdapter.Create(this, options, new WaylandSurfaceEvents(this, events));
    }

    public Result<IPlatformPopup, PlatformException> CreatePopup(
        IPlatformSurface owner, in PopupPlacement placement, InputOrigin origin, ISurfaceEvents events)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(events);
        return _failure is { } failure ? new(failure)
            : WaylandPopupAdapter.Create(this, owner, placement, origin, new WaylandSurfaceEvents(this, events));
    }

    internal void Register(WaylandSurfaceAdapter surface, WaylandInputSurface input)
    {
        _surfaces.Add(surface);
        RegisterInput(input);
        (Services as LinuxServices)?.RegisterAccessibility(surface);
        if (surface is WaylandPopupAdapter popup)
        {
            _popupStack.Add(popup);
        }
    }

    internal void RegisterInput(WaylandInputSurface input) => Desktop.InputSurfaces.Add(input.Handle, input);

    internal void DetachInput(WaylandSurfaceAdapter surface)
    {
        if (surface.Input is { } input && input.Unregister(Desktop.InputSurfaces))
        {
            ForgetNativeInput(input.Handle);
        }
    }

    internal void RecreatePopup(WaylandPopupAdapter root)
    {
        // The xdg stack includes independent popups above this role as well as
        // its descendants. Destroy in native topmost order, then rebuild the
        // same order while the framework keeps every control tree alive.
        int first = _popupStack.IndexOf(root);
        if (first < 0)
        {
            throw new InvalidOperationException("The popup native role is not registered on this platform.");
        }

        for (int index = _popupStack.Count - 1; index >= first; index--)
        {
            WaylandPopupAdapter popup = _popupStack[index];
            if (ReferenceEquals(popup.Toplevel, root.Toplevel))
            {
                popup.PrepareRecreation();
            }
        }
    }

    internal bool CanRecreate(WaylandPopupAdapter popup)
    {
        foreach (WaylandPopupAdapter earlier in _popupStack)
        {
            if (ReferenceEquals(earlier.Toplevel, popup.Toplevel) && earlier.IsRecreating)
            {
                return ReferenceEquals(earlier, popup);
            }
        }

        return true;
    }

    internal bool IsRebuildingPopupStack(WaylandSurfaceAdapter parent)
    {
        var toplevel = parent is WaylandPopupAdapter popup ? popup.Toplevel : parent;
        foreach (var entry in _popupStack)
        {
            if (entry.IsRecreating && ReferenceEquals(entry.Toplevel, toplevel))
            {
                return true;
            }
        }

        return false;
    }

    internal void Unregister(WaylandSurfaceAdapter surface)
    {
        (Services as LinuxServices)?.UnregisterAccessibility(surface);
        DetachInput(surface);
        _surfaces.Remove(surface);
        if (surface is WaylandPopupAdapter popup)
        {
            _popupStack.Remove(popup);
        }
        _retired.Add(surface);
    }

    internal void ForgetInput(WaylandSurfaceAdapter surface)
    {
        if (surface.Input is { } input && input.IsRegistered(Desktop.InputSurfaces))
        {
            ForgetNativeInput(input.Handle);
        }
    }

    private void ForgetNativeInput(nint handle)
    {
        foreach (WaylandSeat seat in Desktop.Seats)
        {
            seat.ForgetSurface(handle);
        }
    }

    internal WaylandSeat? FindOriginSeat(WaylandSurfaceAdapter surface, InputOrigin origin, WaylandInputAuthority authority,
        out uint serial)
    {
        serial = 0;
        if (origin == InputOrigin.None || !surface.HasNativeInput)
        {
            return null;
        }

        foreach (WaylandSeat seat in Desktop.Seats)
        {
            if (Desktop.Origins.TryGet(origin, surface.InputHandle, seat.Proxy.Handle, authority, out serial))
            {
                return seat;
            }
        }

        return null;
    }

    internal void TrackActivation(WaylandActivation activation) => _activations.Add(activation);

    internal void UntrackActivation(WaylandActivation activation) => _activations.Remove(activation);

    internal void RecordEvent() => _eventGeneration++;

    internal void ReportFailure(PlatformException failure) => _failure ??= failure;

    private void InitializeServices()
    {
        if (_servicesStarted || Services is not LinuxServices services)
        {
            return;
        }

        _servicesStarted = true;
        services.InitializePortal();
        // Cold startup uses the same native poll before the first frame. It
        // executes no framework turns; every sink remains inside this Wait.
        long until = (long)Int128.Min(long.MaxValue, (Int128)Time.GetTimestamp() + Time.TimestampFrequency / 4);
        while (!services.AppearanceReady && Time.GetTimestamp() < until)
        {
            services.Pump();
            if (services.AppearanceReady)
            {
                break;
            }

            var waited = Desktop.Wait(until);
            if (!waited.IsSuccess)
            {
                ReportFailure(waited.Error);
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CleanupFailures failures = default;
        Desktop.Bus = null;
        try
        {
            if (Services is IDisposable services)
            {
                services.Dispose();
            }
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        var remaining = _surfaces.ToArray();
        foreach (var surface in remaining)
        {
            try
            {
                surface.Dispose();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        _surfaces.Clear();
        try
        {
            _cursors.Dispose();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            Desktop.Dispose();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            _cursors.ReleaseAfterDisconnect();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        foreach (var surface in remaining)
        {
            if (!_retired.Contains(surface))
            {
                _retired.Add(surface);
            }
        }

        foreach (var surface in _retired)
        {
            try
            {
                surface.ReleaseAfterDisconnect();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        _retired.Clear();
        failures.ThrowIfAny();
    }

    private void EmitPending()
    {
        if (_activations.Count > 0)
        {
            long now = Time.GetTimestamp();
            for (int i = _activations.Count - 1; i >= 0; i--)
            {
                var activation = _activations[i];
                if (activation.Deadline <= now) { activation.Expire(); }
            }
        }
        for (int index = 0; index < _surfaces.Count; index++)
        {
            WaylandSurfaceAdapter surface = _surfaces[index];
            surface.EmitPending();
            if (surface.Failure is { } error)
            {
                ReportFailure(error);
            }
        }

        foreach (WaylandSeat seat in Desktop.Seats)
        {
            seat.EmitRepeat();
            if (seat.Failure is { } error)
            {
                ReportFailure(error);
            }

        }

        Desktop.ResumeClipboardReads();
        var refreshed = _cursors.Update();
        if (!refreshed.IsSuccess)
        {
            ReportFailure(refreshed.Error);
        }

        if (Desktop.Failure is { } desktopError)
        {
            ReportFailure(desktopError);
        }

        for (int index = _retired.Count - 1; index >= 0; index--)
        {
            if (!_retired[index].HasLiveStorage)
            {
                _retired.RemoveAt(index);
            }
        }
    }

    private void BackdropChanged()
    {
        foreach (var surface in _surfaces)
        {
            if (surface is WaylandWindowAdapter window) { window.BackdropChanged(); }
        }
    }

    private void OutputsChanged()
    {
        foreach (WaylandSurfaceAdapter surface in _surfaces)
        {
            surface.OutputsChanged();
        }
    }
}
