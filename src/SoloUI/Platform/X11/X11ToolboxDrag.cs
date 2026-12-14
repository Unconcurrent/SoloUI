using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed class X11ToolboxDrag(X11Surface source, X11Origin press, X11DevicePair devices, ToolboxDrag receipt, DragData data)
    : IDisposable
{
    private const uint _pointerEvents = (1 << 4) | (1 << 5) | (1 << 6);
    private const uint _keyboardEvents = (1 << 2) | (1 << 3);
    private readonly X11ToolboxCursors _cursors = new(source.Platform);
    private readonly TaskCompletionSource<Result<DragEffects, PlatformException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private X11Surface? _target;
    private PointF _point;
    private SynchronousDrop? _arrival;
    private uint _cursor;
    private bool _pointerGrab;
    private bool _keyboardGrab;

    internal bool Finished { get; private set; }
    internal ValueTask<Result<DragEffects, PlatformException>> Completion => new(_completion.Task);
    private X11Platform Platform => source.Platform;
    private X11Connection Connection => Platform.Desktop.Connection;

    internal static Result<X11ToolboxDrag, PlatformException> Start(
        X11Surface source, X11Origin press, ToolboxDrag receipt, DragData data, InputOrigin origin)
    {
        var pair = X11DeviceGrabs.Pair(source.Platform.Desktop.Connection, press.Device);
        if (!pair.IsSuccess) { return new(pair.Error); }
        if (pair.Value.Pointer != press.Device)
        {
            return new(new PlatformException("The original X11 Toolbox press does not belong to a master pointer."));
        }

        var drag = new X11ToolboxDrag(source, press, pair.Value, receipt, data);
        bool started = false;
        try
        {
            var result = drag.Initialize(origin);
            if (!result.IsSuccess) { return new(result.Error); }
            started = true;
            return new(drag);
        }
        finally
        {
            if (!started) { drag.Dispose(); }
        }
    }

    private Result<PlatformException> Initialize(InputOrigin origin)
    {
        var prepared = _cursors.Initialize(receipt.Visual, source.Configuration.Scale);
        if (!prepared.IsSuccess) { return prepared; }
        var keyboard = X11DeviceGrabs.Grab(Connection, source.Window, press.Timestamp,
            devices.Keyboard, ownerEvents: false, _keyboardEvents);
        if (!keyboard.IsSuccess) { return keyboard; }
        _keyboardGrab = true;

        _cursor = _cursors.Select(accepts: false, projected: false);
        var pointer = GrabPointer(press.Timestamp, _cursor);
        if (!pointer.IsSuccess) { return pointer; }
        _pointerGrab = true;
        return receipt.TryIssue(source, origin)
            ? default : new(new PlatformException("The original X11 Toolbox showing has retired."));
    }

    private Result<PlatformException> GrabPointer(uint time, uint cursor) =>
        X11DeviceGrabs.Grab(Connection, source.Window, time, devices.Pointer, ownerEvents: false, _pointerEvents, cursor);

    internal bool OwnsKeyboard(ushort device) => _keyboardGrab && device == devices.Keyboard;
    internal bool OwnsPointer(ushort device) => _pointerGrab && device == devices.Pointer;
    internal bool Involves(X11Surface surface) =>
        ReferenceEquals(surface, source) || surface.Events is WindowHost host && receipt.Targets(host);

    internal void Input(ushort kind, uint button, PointF root, KeyModifiers modifiers)
    {
        if (kind != 6 && (kind != 5 || button != press.Button)) { return; }
        if (!IsLive) { Dispose(); return; }
        var destination = FindTarget(new Point(LayoutRounding.RoundPhysical(root.X), LayoutRounding.RoundPhysical(root.Y)));
        if (!ReferenceEquals(destination.Surface, _target)) { Leave(); }
        var enter = _target is null;
        (_target, _point) = destination;
        if (_target is { } target)
        {
            target.Events.Drag(Message(enter ? DragInputKind.Enter : DragInputKind.Over, modifiers));
        }
        if (kind == 5) { Release(modifiers); }
        else { _ = UpdateCursor(); }
    }

    private (X11Surface? Surface, PointF Point) FindTarget(Point root)
    {
        uint rootWindow = Connection.Screen.Root;
        uint window = rootWindow;
        for (int depth = 0; window != 0 && depth < 64; depth++)
        {
            var translated = X11Coordinates.TranslateWithChild(Connection, rootWindow, window, root);
            if (!translated.IsSuccess) { break; }
            if (Platform.FindSurface(window) is { } surface)
            {
                if (CanReceive(surface))
                {
                    float scale = surface.Configuration.Scale;
                    return (surface, new(translated.Value.Position.X / scale, translated.Value.Position.Y / scale));
                }
                break;
            }
            window = translated.Value.Child;
        }
        return default;
    }

    private DragInput Message(DragInputKind kind, KeyModifiers modifiers, SynchronousDrop? arrival = null) =>
        new(default, kind, _point, data, DragEffects.Copy, modifiers,
            arrival is null ? DragEffects.None : DragEffects.Copy,
            kind == DragInputKind.Leave ? DragEffects.None : DragEffects.Copy, arrival);

    private void Release(KeyModifiers modifiers)
    {
        ReleaseGrabs();
        if (_target is not { } target) { Dispose(); return; }
        _arrival = new();
        target.Events.Drag(Message(DragInputKind.Drop, modifiers, _arrival));
    }

    private bool IsLive => receipt.IsLive && source.Mapped && !source.IsDisposed;

    internal bool Pump()
    {
        if (Finished) { return false; }
        if (_arrival is { Started: true }) { Finish(new(DragEffects.Copy)); return true; }
        if (_arrival is { Refused: true } || !IsLive || _arrival is not null && !CanReceive(_target))
        {
            Dispose();
            return true;
        }
        return _pointerGrab && UpdateCursor();
    }

    private bool UpdateCursor()
    {
        uint cursor = _cursors.Select(CanReceive(_target), receipt.ShowsProjection);
        if (cursor == _cursor) { return false; }
        // XIGrabDevice replaces this client's existing grab, preserving its device and event mask.
        var changed = GrabPointer(0, cursor);
        if (!changed.IsSuccess) { Finish(new(changed.Error)); }
        else { _cursor = cursor; }
        return true;
    }

    private bool CanReceive(X11Surface? target) =>
        target is { Mapped: true, IsDisposed: false, Events: WindowHost host } && host.CanReceiveToolboxDrag(receipt);

    private void Leave()
    {
        if (_target is { Mapped: true, IsDisposed: false } target)
        {
            target.Events.Drag(Message(DragInputKind.Leave, KeyModifiers.None));
        }
        _target = null;
    }

    private void ReleaseGrabs()
    {
        if (_pointerGrab)
        {
            _pointerGrab = false;
            _ = X11DeviceGrabs.Release(Connection, devices.Pointer);
            _ = Platform.RetireDragPress(press);
        }
        if (_keyboardGrab)
        {
            _keyboardGrab = false;
            _ = X11DeviceGrabs.Release(Connection, devices.Keyboard);
        }
    }

    private void Finish(Result<DragEffects, PlatformException> result)
    {
        if (Finished) { return; }
        Finished = true;
        if (_arrival is { Started: false } arrival) { arrival.Refuse(); }
        Leave();
        ReleaseGrabs();
        _cursors.Dispose();
        _completion.SetResult(result);
    }

    public void Dispose() => Finish(new(DragEffects.None));
}
