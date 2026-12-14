using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed class X11Desktop : ILinuxDesktop, IDisposable
{
    private readonly X11Poll _poll;
    private WpeWebRuntime? _webViewRuntime;
    private bool _disposed;
    private long _monitorGeneration;

    private X11Desktop(X11Connection connection, LinuxWake wake, X11Atoms atoms, X11Clipboard clipboard, TimeProvider time,
        X11BackendOptions options)
    {
        Connection = connection;
        Wake = wake;
        Atoms = atoms;
        Clipboard = clipboard;
        Time = time;
        Clock = new(time);
        Monitors = new(connection, (options & X11BackendOptions.LegacyMonitorQuery) != 0);
        WindowManager = new(connection, atoms);
        Backdrop = new(connection, WindowManager, time);
        Keyboard = new(connection, Clock,
            Environment.GetEnvironmentVariable("LC_ALL") ?? Environment.GetEnvironmentVariable("LC_CTYPE")
                ?? Environment.GetEnvironmentVariable("LANG") ?? "C.UTF-8");
        _poll = new(connection, wake, time, Dispatch)
        {
            PumpNative = Pump,
            NativeDeadline = () => Math.Min(Backdrop.SelectionDeadline,
                Math.Min(Clipboard.Deadline, InteractionDeadline?.Invoke() ?? long.MaxValue)),
        };
        Monitors.Changed = () =>
        {
            _monitorGeneration++;
            OutputsChanged?.Invoke();
        };
    }

    internal X11Connection Connection { get; }

    public LinuxWake Wake { get; }

    internal X11Atoms Atoms { get; }

    internal LinuxEventClock Clock { get; }

    internal X11Monitors Monitors { get; }

    internal X11PointerDevices? PointerDevices { get; private set; }

    internal X11WindowManager WindowManager { get; }
    internal X11Backdrop Backdrop { get; }
    internal byte InputOpcode { get; private set; }
    internal Func<long>? InteractionDeadline { get; set; }
    internal Func<bool>? PumpInteractions { get; set; }

    internal X11Keyboard Keyboard { get; }

    internal X11Clipboard Clipboard { get; }

    public TimeProvider Time { get; }

    public ILinuxBusPoll? Bus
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

    public LinuxDesktopPreferences Preferences { get; private set; } = LinuxDesktopPreferences.Default;

    internal PlatformException? Failure { get; private set; }

    internal Action<nint>? NativeEvent { get; set; }

    internal Action? OutputsChanged { get; set; }

    public void UpdatePreferences(in LinuxDesktopPreferences preferences) => Preferences = preferences;

    public bool HasClipboard => !_disposed;
    public IMimeClipboard? MimeClipboard => HasClipboard ? Clipboard : null;

    internal X11Ime? InputMethod { get; set; }

    public bool HasInputMethods => InputMethod?.Available == true;

    public ValueTask<Result<string, ClipboardUnavailableException>> ReadClipboard(CancellationToken cancellationToken) =>
        Clipboard.GetText(0, cancellationToken);

    // CurrentTime is intentional on X11: programmatic clipboard changes have no
    // input authority requirement, and an old click time may predate a new owner.
    public Result<ClipboardUnavailableException> SetClipboardText(string text) => Clipboard.SetText(text, 0);

    internal float InitialScale => ScaleAt(Point.Empty);

    internal float ScaleAt(Point point)
    {
        if (WindowManager.FontScale is { } requested) { return Math.Clamp(requested, 0.5f, 8f); }
        var monitor = MonitorAt(point);
        return monitor.Millimeters.Width > 0 && monitor.Pixels.Width > 0
            ? Math.Clamp(monitor.Pixels.Width * 25.4f / monitor.Millimeters.Width / 96f, 0.5f, 8f) : 1f;
    }

    internal RectangleF SuggestedBounds(Point position, float scale)
    {
        var pixels = DisplayBounds(position);
        return new(pixels.X / scale, pixels.Y / scale, pixels.Width / scale, pixels.Height / scale);
    }

    internal Rectangle DisplayBounds(Point point)
    {
        var monitor = MonitorAt(point).Pixels;
        if (WindowManager.WorkArea is not { } desktop) { return monitor; }
        var available = Rectangle.Intersect(monitor, desktop);
        return available.Width > 0 && available.Height > 0 ? available : monitor;
    }

    private X11Monitor MonitorAt(Point point)
    {
        var primary = default(X11Monitor);
        foreach (var monitor in Monitors.Current)
        {
            if (monitor.Pixels.Contains(point)) { return monitor; }
            if (monitor.Primary || primary.Pixels.IsEmpty) { primary = monitor; }
        }
        if (!primary.Pixels.IsEmpty) { return primary; }
        var screen = Connection.Screen;
        return new(0, true, new Rectangle(0, 0, screen.Width, screen.Height),
            new SizeF(screen.MillimetersWidth, screen.MillimetersHeight));
    }

    internal static Result<X11Desktop, PlatformException> Create(TimeProvider time, X11BackendOptions options)
    {
        var connected = X11Connection.Create();
        if (!connected.IsSuccess)
        {
            return new(connected.Error);
        }

        LinuxWake? wake = null;
        X11Clipboard? clipboard = null;
        X11Desktop? desktop = null;
        bool transferred = false;
        try
        {
            var woken = LinuxWake.Create();
            if (!woken.IsSuccess)
            {
                return new(new PlatformException("The X11 wake descriptor could not be created.", woken.Error));
            }

            wake = woken.Value;
            var atoms = X11Atoms.Create(connected.Value);
            if (!atoms.IsSuccess)
            {
                return new(atoms.Error);
            }

            var selected = X11Clipboard.Create(connected.Value, atoms.Value, time);
            if (!selected.IsSuccess)
            {
                return new(selected.Error);
            }

            clipboard = selected.Value;
            desktop = new(connected.Value, wake, atoms.Value, clipboard, time, options);
            var input = X11Extensions.InitializeInput(connected.Value, out byte inputOpcode, out bool deviceSources);
            desktop.InputOpcode = inputOpcode;
            if (input.IsSuccess && deviceSources && X11Extensions.WatchInputDevices(connected.Value).IsSuccess)
            {
                desktop.PointerDevices = new(connected.Value, atoms.Value);
                desktop.PointerDevices.Refresh();
            }
            var keyboard = input.IsSuccess ? desktop.Keyboard.Start() : input;
            var monitors = keyboard.IsSuccess ? desktop.Monitors.Start() : keyboard;
            if (!monitors.IsSuccess)
            {
                return new(monitors.Error);
            }

            var watched = desktop.WatchWindowManager();
            if (!watched.IsSuccess) { return new(watched.Error); }
            desktop.WindowManager.Refresh();
            desktop.Backdrop.Refresh();
            transferred = true;
            return new(desktop);
        }
        catch (DllNotFoundException error)
        {
            return new(new PlatformException("An X11 extension library is unavailable.", error));
        }
        catch (EntryPointNotFoundException error)
        {
            return new(new PlatformException("An X11 extension library is incompatible.", error));
        }
        finally
        {
            if (!transferred)
            {
                if (desktop is not null)
                {
                    desktop.Dispose();
                }
                else
                {
                    try
                    {
                        clipboard?.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            connected.Value.Dispose();
                        }
                        finally
                        {
                            wake?.Dispose();
                        }
                    }
                }
            }
        }
    }

    internal Result<PlatformException> Wait(long deadline)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var waited = _poll.Wait(deadline);
        return !waited.IsSuccess ? waited : Failure is { } failure ? new(failure) : default;
    }

    private unsafe Result<PlatformException> WatchWindowManager()
    {
        uint propertyChanges = 1 << 22;
        return Connection.Check(XcbWindowNative.AttributesChecked(Connection.Handle, Connection.Screen.Root, 1 << 11, &propertyChanges));
    }

    private unsafe void Dispatch(nint nativeEvent)
    {
        if (InputMethod?.Filter(nativeEvent) == true) { return; }
        byte* data = (byte*)nativeEvent;
        byte kind = (byte)(data[0] & 0x7f);
        Backdrop.Observe(kind, data);
        if (kind == 35 && data[0] == 35 && data[1] == InputOpcode)
        {
            ushort change = *(ushort*)(data + 8);
            if (change == 11 || change == 1 && data[20] == 2) { PointerDevices?.Refresh(); }
        }
        if (kind == Monitors.FirstEvent || kind == Monitors.FirstEvent + 1)
        {
            Monitors.Refresh();
        }
        else if (kind == Keyboard.FirstEvent)
        {
            var changed = Keyboard.StateEvent(nativeEvent);
            if (!changed.IsSuccess)
            {
                Failure ??= changed.Error;
            }
        }

        if (kind == 28 && *(uint*)((byte*)nativeEvent + 4) == Connection.Screen.Root)
        {
            uint atom = *(uint*)((byte*)nativeEvent + 8);
            if (atom == Atoms["_NET_SUPPORTED"] || atom == Atoms["_NET_SUPPORTING_WM_CHECK"] ||
                atom == Atoms["_NET_WORKAREA"] || atom == Atoms["_NET_CURRENT_DESKTOP"] ||
                atom == Atoms["_NET_NUMBER_OF_DESKTOPS"] || atom == Atoms["RESOURCE_MANAGER"])
            {
                WindowManager.Refresh();
                Backdrop.Refresh();
                OutputsChanged?.Invoke();
            }
        }
        Clipboard.NativeEvent(nativeEvent);
        NativeEvent?.Invoke(nativeEvent);
    }

    private bool Pump()
    {
        long previous = _monitorGeneration;
        var monitors = Monitors.Pump();
        if (!monitors.IsSuccess)
        {
            Failure ??= monitors.Error;
        }

        bool clipboard = Clipboard.Pump();
        bool backdrop = Backdrop.Pump();
        bool interactions = PumpInteractions?.Invoke() == true;
        return clipboard || backdrop || interactions || previous != _monitorGeneration || Failure is not null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        NativeEvent = null;
        OutputsChanged = null;
        Backdrop.Changed = null;
        PumpInteractions = null;
        InteractionDeadline = null;
        _poll.Bus = null;
        var failures = default(CleanupFailures);
        failures.Capture(Clipboard, static clipboard => clipboard.Dispose());
        failures.Capture(Monitors, static monitors => monitors.Dispose());
        failures.Capture(Keyboard, static keyboard => keyboard.Dispose());
        failures.Capture(_webViewRuntime, static runtime => runtime?.Dispose());
        failures.Capture(Connection, static connection => connection.Dispose());
        failures.Capture(Wake, static wake => wake.Dispose());
        failures.ThrowIfAny();
    }
}
