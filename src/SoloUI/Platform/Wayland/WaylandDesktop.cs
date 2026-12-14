using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

// Connection-local native resources. This owns no framework routing or timers.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandDesktop : IWaylandRegistryEvents, IWaylandEvents, ILinuxDesktop, IDisposable
{
    private readonly WaylandRegistry _registry;
    private readonly WaylandProxy _compositor;
    private readonly WaylandProxy _sharedMemory;
    private readonly WaylandProxy _shell;
    private readonly WaylandProxy _decoration;
    private readonly WaylandWindowIcons _icons;
    private readonly WaylandProxy _viewporter;
    private readonly WaylandProxy _fractionalScale;
    private readonly WaylandProxy _cursorShapes;
    private readonly WaylandProxy _exporter;
    private readonly WaylandProxy _textInputManager;
    private readonly WaylandProxy _dialogs;
    private readonly WaylandProxy _sessionManager;
    internal WaylandProxy Activation { get; }
    private readonly WaylandProxy _dataManager;
    private readonly WaylandProxy _pointerGestures;
    internal WaylandProxy BackgroundEffects { get; }
    private uint? _backgroundEffectsName;
    internal bool BackgroundBlur { get; private set; }
    internal Action? BackdropChanged { get; set; }
    private readonly Dictionary<uint, WaylandSeat> _seats = [];
    private readonly Dictionary<uint, WaylandOutput> _outputs = [];
    private readonly LinuxEventClock _eventClock;
    private readonly WaylandPoll _poll;
    private WpeWebRuntime? _webViewRuntime;
    private bool _initialized;
    private bool _disposed;

    private WaylandDesktop(WaylandConnection connection, LinuxWake wake, TimeProvider time)
    {
        Connection = connection;
        Wake = wake;
        Time = time;
        _eventClock = new(time);
        Transfers = new(time);
        _poll = new(connection, wake, time) { Transfers = Transfers };
        _registry = new(connection, this);
        _compositor = new(connection, this);
        _sharedMemory = new(connection, this);
        _shell = new(connection, this);
        _decoration = new(connection, this);
        _icons = new(connection);
        _viewporter = new(connection, this);
        _fractionalScale = new(connection, this);
        _cursorShapes = new(connection, this);
        _exporter = new(connection, this);
        _textInputManager = new(connection, this);
        _dialogs = new(connection, this);
        _sessionManager = new(connection, this);
        Activation = new(connection, this);
        _dataManager = new(connection, this);
        _pointerGestures = new(connection, this);
        BackgroundEffects = new(connection, this);
        Globals = new(connection, _compositor, _sharedMemory, _shell, _decoration, _viewporter, _fractionalScale,
            OutputScales, _dialogs, _icons, _sessionManager);
    }

    internal LinuxPipeTransfers Transfers { get; }

    internal WaylandConnection Connection { get; }

    internal LinuxWake Wake { get; }

    internal TimeProvider Time { get; }

    internal LinuxDesktopPreferences Preferences { get; private set; } = LinuxDesktopPreferences.Default;

    internal void UpdatePreferences(in LinuxDesktopPreferences preferences)
    {
        if (Preferences != preferences)
        {
            Preferences = preferences;
            foreach (var seat in _seats.Values)
            {
                seat.SetWheelLines(preferences.WheelLines);
            }
        }
    }

    internal ILinuxBusPoll? Bus
    {
        get => _poll.Bus;
        set => _poll.Bus = value;
    }

    internal WpeWebRuntime WebRuntime
    {
        get
        {
            if (_webViewRuntime is not null) { return _webViewRuntime; }
            _webViewRuntime = new();
            _poll.Glib = _webViewRuntime.Poll;
            return _webViewRuntime;
        }
    }

    internal WaylandWindowGlobals Globals { get; }

    internal Dictionary<nint, int> OutputScales { get; } = [];

    internal Dictionary<nint, WaylandInputSurface> InputSurfaces { get; } = [];

    internal WaylandInputOrigins Origins { get; } = new();

    internal Dictionary<uint, WaylandSeat>.ValueCollection Seats => _seats.Values;

    internal bool SupportsTextInput => _textInputManager.IsBound;

    internal bool SupportsDataDevice => _dataManager.IsBound;

    internal WaylandProxy CursorShapes => _cursorShapes;

    internal WaylandProxy Exporter => _exporter;

    internal Action? OutputsChanged { get; set; }

    internal PlatformException? Failure { get; private set; }

    internal static Result<WaylandDesktop, PlatformException> Create(TimeProvider time, WaylandBackendOptions options)
    {
        var connected = WaylandConnection.Create();
        if (!connected.IsSuccess)
        {
            return new(new PlatformException("The Wayland display could not be opened.", connected.Error));
        }

        var woken = LinuxWake.Create();
        if (!woken.IsSuccess)
        {
            connected.Value.Dispose();
            return new(new PlatformException("The Wayland wake descriptor could not be created.", woken.Error));
        }

        var desktop = new WaylandDesktop(connected.Value, woken.Value, time);
        bool transferred = false;
        try
        {
            var result = desktop.Initialize(options);
            if (!result.IsSuccess)
            {
                return new(result.Error);
            }

            transferred = true;
            return new(desktop);
        }
        finally
        {
            if (!transferred)
            {
                desktop.Dispose();
            }
        }
    }

    internal Result<PlatformException> Wait(long deadline) => _poll.Wait(Math.Min(deadline, ClipboardReadDeadline));

    public void GlobalAdded(in WaylandGlobal global)
    {
        if (_initialized)
        {
            BindDevice(global);
        }
    }

    public void GlobalRemoved(in WaylandGlobal global)
    {
        if (_seats.Remove(global.Name, out WaylandSeat? seat))
        {
            seat.Removed();
        }

        if (_outputs.Remove(global.Name, out WaylandOutput? output))
        {
            output.Dispose();
            OutputsChanged?.Invoke();
        }

        if (_backgroundEffectsName == global.Name)
        {
            _backgroundEffectsName = null;
            BackgroundEffects.Destroy((uint)ExtBackgroundEffectManagerV1Request.Destroy);
            SetBackgroundBlur(false);
        }

        // Removing a global prevents new binds; objects already bound to it
        // remain valid under wl_registry's existing-object lifetime contract.
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _shell) && opcode == (uint)XdgWmBaseEvent.Ping)
        {
            WaylandArgument serial = arguments[0];
            _shell.Send((uint)XdgWmBaseRequest.Pong, new ReadOnlySpan<WaylandArgument>(&serial, 1));
        }
        else if (ReferenceEquals(proxy, BackgroundEffects) && opcode == (uint)ExtBackgroundEffectManagerV1Event.Capabilities)
        {
            SetBackgroundBlur((arguments[0].Unsigned & 1u) != 0);
        }
    }

    private void SetBackgroundBlur(bool supported)
    {
        if (BackgroundBlur == supported) { return; }
        BackgroundBlur = supported;
        BackdropChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RetireClipboardReads();
        var failures = default(CleanupFailures);
        failures.Capture(this, static desktop => desktop.FinishSessionRetirements());
        foreach (WaylandSeat seat in _seats.Values)
        {
            failures.Capture(seat, static current => current.Dispose());
        }

        foreach (WaylandOutput output in _outputs.Values)
        {
            failures.Capture(output, static current => current.Dispose());
        }

        failures.Capture(Transfers, static transfers => transfers.Dispose());
        RetireGlobal(BackgroundEffects, (uint)ExtBackgroundEffectManagerV1Request.Destroy, ref failures);
        RetireGlobal(_pointerGestures, (uint)ZwpPointerGesturesV1Request.Release, ref failures);
        RetireGlobal(_cursorShapes, (uint)WpCursorShapeManagerV1Request.Destroy, ref failures);
        RetireGlobal(_exporter, (uint)ZxdgExporterV2Request.Destroy, ref failures);
        RetireGlobal(_textInputManager, (uint)ZwpTextInputManagerV3Request.Destroy, ref failures);
        RetireGlobal(Activation, (uint)XdgActivationV1Request.Destroy, ref failures);
        RetireGlobal(_dialogs, (uint)XdgWmDialogV1Request.Destroy, ref failures);
        RetireGlobal(_sessionManager, (uint)XdgSessionManagerV1Request.Destroy, ref failures);
        RetireGlobal(_fractionalScale, (uint)WpFractionalScaleManagerV1Request.Destroy, ref failures);
        RetireGlobal(_viewporter, (uint)WpViewporterRequest.Destroy, ref failures);
        RetireGlobal(_decoration, (uint)ZxdgDecorationManagerV1Request.Destroy, ref failures);
        RetireGlobal(_icons.Proxy, (uint)XdgToplevelIconManagerV1Request.Destroy, ref failures);
        RetireGlobal(_shell, (uint)XdgWmBaseRequest.Destroy, ref failures);
        failures.Capture(_dataManager, static proxy => proxy.Dispose());
        failures.Capture(_sharedMemory, static proxy => proxy.Dispose());
        failures.Capture(_compositor, static proxy => proxy.Dispose());
        failures.Capture(_registry, static registry => registry.Dispose());
        failures.Capture(_webViewRuntime, static runtime => runtime?.Dispose());
        failures.Capture(Connection, static connection => connection.Dispose());
        failures.Capture(Wake, static wake => wake.Dispose());
        _seats.Clear();
        _outputs.Clear();
        InputSurfaces.Clear();
        failures.ThrowIfAny();
    }

    private static void RetireGlobal(WaylandProxy proxy, uint destroy, ref CleanupFailures failures)
    {
        failures.Capture((proxy, destroy), static state => state.proxy.Destroy(state.destroy));
        failures.Capture(proxy, static current => current.Dispose());
    }

    private Result<PlatformException> Initialize(WaylandBackendOptions options)
    {
        var started = _registry.Start();
        if (!started.IsSuccess)
        {
            return new(started.Error as PlatformException
                ?? new PlatformException("Wayland registry discovery failed.", started.Error));
        }

        long discoveryDeadline = (long)Int128.Min(long.MaxValue, (Int128)Time.GetTimestamp() + (Int128)Time.TimestampFrequency * 5);
        while (!_registry.Ready)
        {
            if (Time.GetTimestamp() >= discoveryDeadline)
            {
                return new(new PlatformException("The Wayland compositor did not finish registry discovery."));
            }

            var waited = Wait(discoveryDeadline);
            if (!waited.IsSuccess)
            {
                return waited;
            }
        }

        foreach (var binding in new (string Name, nint Metadata, WaylandProxy Proxy, uint Version)[]
        {
            ("wl_compositor", Connection.Protocols.WlCompositor, _compositor, 6),
            ("wl_shm", Connection.Protocols.WlShm, _sharedMemory, 1),
            ("xdg_wm_base", Connection.Protocols.XdgWmBase, _shell,
                (options & WaylandBackendOptions.LegacyShell) != 0 ? 2u : 6u),
        })
        {
            var result = Bind(binding.Name, binding.Metadata, binding.Proxy, binding.Version, required: true);
            if (!result.IsSuccess)
            {
                return result;
            }
        }

        BindOptional(options, WaylandBackendOptions.NoDecoration, "zxdg_decoration_manager_v1",
            Connection.Protocols.ZxdgDecorationManagerV1, _decoration);
        BindOptional(options, WaylandBackendOptions.None, "xdg_toplevel_icon_manager_v1",
            Connection.Protocols.XdgToplevelIconManagerV1, _icons.Proxy);
        BindOptional(options, WaylandBackendOptions.NoViewport, "wp_viewporter", Connection.Protocols.WpViewporter, _viewporter);
        BindOptional(options, WaylandBackendOptions.NoFractionalScale, "wp_fractional_scale_manager_v1",
            Connection.Protocols.WpFractionalScaleManagerV1, _fractionalScale);
        BindOptional(options, WaylandBackendOptions.NoCursorShapes, "wp_cursor_shape_manager_v1",
            Connection.Protocols.WpCursorShapeManagerV1, _cursorShapes);
        BindOptional(options, WaylandBackendOptions.NoPortalParentExport, "zxdg_exporter_v2",
            Connection.Protocols.ZxdgExporterV2, _exporter);
        BindOptional(options, WaylandBackendOptions.NoTextInput, "zwp_text_input_manager_v3",
            Connection.Protocols.ZwpTextInputManagerV3, _textInputManager);
        BindOptional(options, WaylandBackendOptions.NoActivation, "xdg_activation_v1", Connection.Protocols.XdgActivationV1, Activation);
        BindOptional(options, WaylandBackendOptions.NoModalHints, "xdg_wm_dialog_v1",
            Connection.Protocols.XdgWmDialogV1, _dialogs);
        BindOptional(options, WaylandBackendOptions.None, "xdg_session_manager_v1",
            Connection.Protocols.XdgSessionManagerV1, _sessionManager);
        BindOptional(options, WaylandBackendOptions.NoDataDevice, "wl_data_device_manager",
            Connection.Protocols.WlDataDeviceManager, _dataManager, 3);
        BindOptional(options, WaylandBackendOptions.NoPointerHold, "zwp_pointer_gestures_v1",
            Connection.Protocols.ZwpPointerGesturesV1, _pointerGestures, 3, 3);
        _initialized = true;
        foreach (WaylandGlobal global in _registry.Globals)
        {
            BindDevice(global);
        }

        return Failure is { } error ? new(error) : default;
    }

    private void BindOptional(WaylandBackendOptions options, WaylandBackendOptions disabled,
        string name, nint metadata, WaylandProxy proxy, uint version = 1, uint minimumVersion = 1)
    {
        if ((options & disabled) == 0)
        {
            var result = Bind(name, metadata, proxy, version, required: false, minimumVersion);
            if (!result.IsSuccess)
            {
                Failure ??= result.Error;
            }
        }
    }

    private Result<PlatformException> Bind(
        string name, nint metadata, WaylandProxy proxy, uint version, bool required, uint minimumVersion = 1)
    {
        if (!_registry.TryGet(name, out WaylandGlobal global) || global.Version < minimumVersion)
        {
            return required ? new(new PlatformException("The compositor does not offer required protocol " + name + ".")) : default;
        }

        var bound = _registry.Bind(global, metadata, version, proxy);
        return bound.IsSuccess ? default : new(bound.Error as PlatformException
            ?? new PlatformException("The compositor protocol could not be bound: " + name, bound.Error));
    }

    private void BindDevice(in WaylandGlobal global)
    {
        if (global.Interface == "ext_background_effect_manager_v1")
        {
            if (!BackgroundEffects.IsBound &&
                _registry.Bind(global, Connection.Protocols.ExtBackgroundEffectManagerV1, 1, BackgroundEffects).IsSuccess)
            {
                _backgroundEffectsName = global.Name;
            }
        }
        else if (global.Interface == "wl_seat")
        {
            var seat = new WaylandSeat(Connection, InputSurfaces, Origins, _eventClock,
                Environment.GetEnvironmentVariable("LC_ALL") ?? Environment.GetEnvironmentVariable("LC_CTYPE")
                    ?? Environment.GetEnvironmentVariable("LANG") ?? "C.UTF-8",
                _textInputManager, _dataManager, Transfers, Preferences.WheelLines, _pointerGestures);
            var bound = seat.Bind(_registry, global);
            if (bound.IsSuccess)
            {
                _seats.Add(global.Name, seat);
            }
            else
            {
                seat.Dispose();
                Failure ??= bound.Error as PlatformException
                    ?? new PlatformException("The compositor seat could not be bound.", bound.Error);
            }
        }
        else if (global.Interface == "wl_output")
        {
            var output = new WaylandOutput(this);
            var bound = output.Bind(_registry, global);
            if (bound.IsSuccess)
            {
                _outputs.Add(global.Name, output);
            }
            else
            {
                output.Dispose();
                Failure ??= bound.Error as PlatformException
                    ?? new PlatformException("The compositor output could not be bound.", bound.Error);
            }
        }
    }
}
