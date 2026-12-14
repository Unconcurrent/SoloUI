using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

// One real native seat, with capability-driven device lifetimes. Bind at most
// version nine so key repeat remains client-driven, never doubled with v10 repeats.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandSeat : IWaylandEvents, IDisposable
{
    private readonly WaylandConnection _connection;
    private readonly WaylandSeatContext _context;
    private readonly WaylandProxy _proxy;
    private readonly string _locale;
    private WaylandPointer? _pointer;
    private WaylandKeyboard? _keyboard;
    private readonly WaylandProxy? _textManager;
    private readonly WaylandProxy? _pointerGestures;
    private WaylandTextInput? _textInput;
    private readonly WaylandProxy? _dataManager;
    private readonly LinuxPipeTransfers? _transfers;
    private WaylandDataDevice? _dataDevice;
    private PlatformException? _failure;

    internal WaylandSeat(WaylandConnection connection, IReadOnlyDictionary<nint, WaylandInputSurface> surfaces,
        WaylandInputOrigins origins, LinuxEventClock eventClock, string locale, WaylandProxy? textManager = null,
        WaylandProxy? dataManager = null, LinuxPipeTransfers? transfers = null, float wheelLines = 3,
        WaylandProxy? pointerGestures = null)
    {
        _connection = connection;
        _locale = locale;
        _textManager = textManager;
        _pointerGestures = pointerGestures;
        _dataManager = dataManager;
        _transfers = transfers;
        _proxy = new WaylandProxy(connection, this);
        _context = new WaylandSeatContext(_proxy, surfaces, origins, eventClock, wheelLines);
    }

    internal WaylandProxy Proxy => _proxy;

    internal WaylandPointer? Pointer => _pointer;

    internal nint KeyboardFocus => _keyboard?.Focus ?? 0;

    internal long Deadline => _keyboard?.Deadline ?? long.MaxValue;

    internal PlatformException? Failure => _failure ?? _keyboard?.Failure ?? _textInput?.Failure ?? _dataDevice?.Failure;

    internal Result<Exception> Bind(WaylandRegistry registry, in WaylandGlobal global)
    {
        var bound = registry.Bind(global, _connection.Protocols.WlSeat, 9, _proxy);
        if (bound.IsSuccess && _textManager is { IsBound: true } manager)
        {
            _textInput = new(_connection, _context);
            _textInput.Initialize(manager, _connection.Protocols);
        }

        if (bound.IsSuccess && _dataManager is { IsBound: true } dataManager && _transfers is { } transfers)
        {
            _dataDevice = new(_connection, _context, dataManager, transfers);
            _dataDevice.Initialize();
        }

        return bound;
    }

    internal WaylandDataDevice? DataDevice => _dataDevice;

    internal void SetWheelLines(float lines)
    {
        _context.WheelLines = lines;
        _pointer?.SetWheelLines(lines);
    }

    internal void UpdateTextInput(WaylandInputSurface surface)
    {
        if (!surface.TextInput.State.Enabled)
        {
            _keyboard?.ResetTextComposition(surface.Handle);
        }

        _textInput?.Update(surface);
    }

    internal void EmitRepeat()
    {
        _pointer?.FlushUnfinishedPopupTransfer();
        _keyboard?.EmitRepeat();
        _dataDevice?.Pump();
    }

    internal void Removed()
    {
        _pointer?.Reset();
        Dispose();
    }

    internal void ForgetSurface(nint surface)
    {
        _dataDevice?.ForgetSurface(surface);
        _pointer?.ForgetSurface(surface);
        _touch?.ForgetSurface(surface);
        _keyboard?.ForgetSurface(surface);
        _textInput?.ForgetSurface(surface);
        _context.Origins.ForgetSurface(surface);
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (opcode == (uint)WlSeatEvent.Capabilities)
        {
            uint capabilities = arguments[0].Unsigned;
            UpdatePointer((capabilities & 1) != 0);
            UpdateKeyboard((capabilities & 2) != 0);
            UpdateTouch((capabilities & 4) != 0);
        }
    }

    public void Dispose()
    {
        var failures = default(CleanupFailures);
        failures.Capture(this, static seat => seat.UpdateTouch(available: false));
        var data = _dataDevice;
        _dataDevice = null;
        if (data is not null)
        {
            failures.Capture(data, static device => device.Dispose());
        }

        var text = _textInput;
        _textInput = null;
        if (text is not null)
        {
            failures.Capture(text, static input => input.Dispose());
        }

        var pointer = _pointer;
        _pointer = null;
        if (pointer is not null)
        {
            failures.Capture(pointer, static input => input.Dispose());
        }

        var keyboard = _keyboard;
        _keyboard = null;
        if (keyboard is not null)
        {
            failures.Capture(keyboard, static input => input.Dispose());
        }

        if (_proxy.IsBound)
        {
            _context.Origins.ForgetSeat(_proxy.Handle);
        }

        if (_proxy.Version >= 5)
        {
            failures.Capture(_proxy, static proxy => proxy.Destroy((uint)WlSeatRequest.Release));
        }

        failures.Capture(_proxy, static proxy => proxy.Dispose());
        failures.ThrowIfAny();
    }

    private void UpdatePointer(bool available)
    {
        if (available && _pointer is null)
        {
            var pointer = new WaylandPointer(_connection, _context);
            nint handle = CreateDevice(WlSeatRequest.GetPointer, _connection.Protocols.WlPointer);
            if (handle == 0)
            {
                pointer.Dispose();
                return;
            }

            pointer.Proxy.Bind(handle);
            _pointer = pointer;
            if (_pointerGestures is { IsBound: true } gestures)
            {
                pointer.BindHoldGesture(_connection, gestures);
            }
        }
        else if (!available && _pointer is not null)
        {
            _pointer.Reset();
            _pointer.Dispose();
            _pointer = null;
        }
    }

    private void UpdateKeyboard(bool available)
    {
        if (available && _keyboard is null)
        {
            var keyboard = new WaylandKeyboard(_connection, _context, _locale);
            nint handle = CreateDevice(WlSeatRequest.GetKeyboard, _connection.Protocols.WlKeyboard);
            if (handle == 0)
            {
                keyboard.Dispose();
                return;
            }

            keyboard.Proxy.Bind(handle);
            _keyboard = keyboard;
        }
        else if (!available && _keyboard is not null)
        {
            _keyboard.Dispose();
            _keyboard = null;
        }
    }

    private nint CreateDevice(WlSeatRequest request, nint metadata)
    {
        WaylandArgument argument = default;
        nint device = _proxy.Create((uint)request, metadata, new ReadOnlySpan<WaylandArgument>(&argument, 1), _proxy.Version);
        if (device == 0)
        {
            _failure ??= new PlatformException("Wayland could not allocate an input device.");
        }

        return device;
    }
}
