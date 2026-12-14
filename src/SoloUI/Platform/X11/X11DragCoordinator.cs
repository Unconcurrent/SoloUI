using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11DragCoordinator(X11Platform platform) : IDisposable
{
    private X11DragTarget? _hover;
    private X11DragTarget? _pending;
    private X11DragSource? _source;
    private X11ToolboxDrag? _toolbox;
    private X11Atoms Atoms => platform.Desktop.Atoms;

    internal long Deadline => Math.Min(_pending?.Deadline ?? long.MaxValue, _source?.Deadline ?? long.MaxValue);

    internal Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> Start(
        X11Surface source, DragData data, DragEffects allowed, InputOrigin origin)
    {
        var externalPeer = source.TakeExternalTextMovePeer();
        if (!platform.Origins.TryGet(source, origin, X11InputAuthority.Drag, out var press) || !press.Held)
        {
            return new(new PlatformException("The original X11 drag press has retired."));
        }
        if (_source is { Finished: false } || _toolbox is { Finished: false } || platform.HasPopupGrab)
        {
            return new(new PlatformException("The X11 drag cannot acquire the original press."));
        }
        if (data.Toolbox is { } receipt)
        {
            if (allowed != DragEffects.Copy) { return new(new PlatformException("An X11 Toolbox drag requires Copy.")); }
            var local = X11ToolboxDrag.Start(source, press, receipt, data, origin);
            if (!local.IsSuccess) { return new(local.Error); }
            _toolbox = local.Value;
            platform.Wake();
            return new(_toolbox.Completion);
        }
        allowed &= DragEffects.Copy | DragEffects.Move | DragEffects.Link;
        if (allowed == DragEffects.None) { return new(new PlatformException("The X11 drag requires an allowed effect.")); }
        var created = X11DragSource.Create(platform, source, data, allowed, press, externalPeer);
        if (!created.IsSuccess) { return new(created.Error); }
        _source = created.Value;
        platform.Wake();
        return new(_source.Completion);
    }

    internal bool RoutePointer(ushort device, ushort kind, uint button, PointF root, uint timestamp, KeyModifiers modifiers)
    {
        if (_toolbox is { } toolbox && toolbox.OwnsPointer(device))
        {
            toolbox.Input(kind, button, root, modifiers);
            return true;
        }
        if (_source is not { } source || !source.Captures(device)) { return false; }
        source.Input(kind, button, root, timestamp, modifiers);
        return true;
    }

    internal bool OwnsToolboxKeyboard(ushort device) => _toolbox?.OwnsKeyboard(device) == true;

    internal void ToolboxKey(in KeyInput input)
    {
        if (input.IsDown && input.Key == Key.Escape) { _toolbox?.Dispose(); }
    }

    internal bool CancelFrom(X11Surface surface)
    {
        if (_source is { Finished: false } source && ReferenceEquals(source.Surface, surface))
        {
            source.Dispose();
            return true;
        }
        return false;
    }

    internal void FlushStatus() => _hover?.FlushStatus();

    internal void NativeEvent(nint nativeEvent)
    {
        _pending?.NativeEvent(nativeEvent);
        byte* data = (byte*)nativeEvent;
        if ((data[0] & 0x7f) != 33 || data[1] != 32) { return; }
        uint window = *(uint*)(data + 4);
        uint message = *(uint*)(data + 8);
        uint sequence = *(uint*)(data + 32);
        uint* words = (uint*)(data + 12);
        if (_source is { } source && window == source.Endpoint)
        {
            if (message == Atoms["XdndStatus"]) { source.Status(words[0], (words[1] & 1) != 0, Effect(words[4]), sequence); }
            else if (message == Atoms["XdndFinished"]) { source.FinishedBy(words[0], (words[1] & 1) != 0, Effect(words[2]), sequence); }
            return;
        }
        if (message == Atoms["XdndEnter"] && platform.FindSurface(window) is { Mapped: true } surface)
        {
            Enter(surface, words, sequence);
            return;
        }
        if (_hover is not { } hover || hover.Surface.Window != window || hover.Source != words[0]) { return; }
        if (message == Atoms["XdndPosition"])
        {
            var root = new Point((short)(words[2] >> 16), (short)words[2]);
            var local = X11Coordinates.Translate(platform.Desktop.Connection, platform.Desktop.Connection.Screen.Root, window, root);
            if (!local.IsSuccess) { hover.RefusePosition(sequence); return; }
            float scale = hover.Surface.Configuration.Scale;
            hover.Position(new(local.Value.X / scale, local.Value.Y / scale), words[3], Effect(words[4]), sequence);
        }
        else if (message == Atoms["XdndLeave"])
        {
            _hover = null;
            hover.Leave();
        }
        else if (message == Atoms["XdndDrop"])
        {
            _hover = null;
            if (_pending is not null) { hover.Drop(words[2], sequence, canDeliver: false); return; }
            _pending = hover;
            hover.Drop(words[2], sequence);
        }
    }

    private void Enter(X11Surface surface, uint* words, uint sequence)
    {
        _hover?.Leave();
        _hover = null;
        uint source = words[0];
        int version = (int)(words[1] >> 24);
        if (source == 0 || version < 3) { return; }
        uint target = (words[1] & 1) != 0 ? ReadTarget(source) : ChooseTarget(new ReadOnlySpan<uint>(words + 2, 3));
        if (target == 0) { return; }
        var actions = X11PropertyReply.Read(platform.Desktop.Connection, source, Atoms["XdndActionList"], 4);
        DragEffects allowed = DragEffects.None;
        bool hasActions = false;
        if (actions.IsSuccess)
        {
            using var property = actions.Value;
            hasActions = property.Type == 4 && property.Format == 32;
            if (hasActions)
            {
                foreach (uint atom in MemoryMarshal.Cast<byte, uint>(property.Bytes)) { allowed |= Effect(atom); }
            }
        }
        _hover = new(platform, surface, source, Math.Min(version, 5), target, allowed, hasActions);
        _source?.BindLocalTarget(_hover, sequence);
        // XdndEnter has no coordinates. The first valid XdndPosition starts managed routing and owns its status.
    }

    private uint ReadTarget(uint source)
    {
        var reply = X11PropertyReply.Read(platform.Desktop.Connection, source, Atoms["XdndTypeList"], 4);
        if (!reply.IsSuccess) { return 0; }
        using var property = reply.Value;
        return property.Type == 4 && property.Format == 32 ? ChooseTarget(MemoryMarshal.Cast<byte, uint>(property.Bytes)) : 0;
    }

    private uint ChooseTarget(ReadOnlySpan<uint> offered)
    {
        foreach (string mime in new[] { "text/uri-list", "text/plain;charset=utf-8", "UTF8_STRING", "text/plain" })
        {
            uint atom = Atoms[mime];
            if (offered.Contains(atom)) { return atom; }
        }
        return 0;
    }

    internal bool Pump()
    {
        bool progressed = _toolbox?.Pump() == true;
        if (_toolbox is { Finished: true }) { _toolbox = null; }
        if (_source is { } source && source.Pump())
        {
            _source = null;
            progressed = true;
        }
        if (_pending is not { } pending) { return progressed; }
        progressed |= pending.Pump();
        if (pending.Finished)
        {
            _pending = null;
            pending.Dispose();
        }
        return progressed;
    }

    internal X11DragSource? FindSource(uint endpoint) =>
        _source is { Finished: false } source && source.Endpoint == endpoint ? source : null;

    internal bool IsPendingRotation(X11DragTarget target, LocalTextRotation rotation) =>
        ReferenceEquals(_pending, target) && target.IsPendingRotation(rotation);

    internal void Accept(X11Surface surface, DragSessionId session, DragEffects effect, LocalTextRotation? rotation)
    {
        if (_hover is { } hover && hover.Surface == surface && hover.Session == session) { hover.Accept(effect, rotation); }
    }

    internal void Complete(X11Surface surface, DragSessionId session, bool accept)
    {
        if (_pending is { } pending && pending.Surface == surface && pending.Session == session) { pending.Complete(accept); }
    }

    internal void Retire(X11Surface surface)
    {
        if (_toolbox is { } toolbox && toolbox.Involves(surface)) { toolbox.Dispose(); }
        _ = CancelFrom(surface);
        if (_hover?.Surface == surface) { _hover.Retire(); _hover = null; }
        if (_pending?.Surface == surface) { _pending.Retire(); _pending = null; }
    }

    internal uint Action(DragEffects effect) => effect switch
    {
        DragEffects.Copy => Atoms["XdndActionCopy"],
        DragEffects.Move => Atoms["XdndActionMove"],
        DragEffects.Link => Atoms["XdndActionLink"],
        _ => 0,
    };

    private DragEffects Effect(uint value) => value == Atoms["XdndActionCopy"] ? DragEffects.Copy
        : value == Atoms["XdndActionMove"] ? DragEffects.Move : value == Atoms["XdndActionLink"] ? DragEffects.Link : DragEffects.None;

    public void Dispose()
    {
        _toolbox?.Dispose();
        _toolbox = null;
        _source?.Dispose();
        _source = null;
        _hover?.Retire();
        _pending?.Retire();
        _hover = null;
        _pending = null;
    }
}
