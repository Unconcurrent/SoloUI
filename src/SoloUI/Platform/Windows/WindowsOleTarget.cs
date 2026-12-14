using System.Runtime.InteropServices.Marshalling;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Platform.Windows;

[GeneratedComClass]
internal sealed unsafe partial class WindowsOleTarget(WindowsSurface surface, WindowsPlatform platform, ISurfaceEvents events)
    : IOleDropTarget
{
    private DragSessionId _session;
    private DragData? _offer;
    private DragEffects _accepted;
    private Win32.Point _point;
    private uint _keys;
    private WindowsTextDrag? _localText;
    private LocalTextRotation? _offeredRotation;
    private LocalTextRotation? _acceptedRotation;

    internal void Accept(DragSessionId session, DragEffects effect, LocalTextRotation? rotation = null)
    {
        if (_session == session)
        {
            bool matchesOffer = ReferenceEquals(_offeredRotation, rotation);
            _accepted = matchesOffer ? effect : DragEffects.None;
            _acceptedRotation = _accepted != DragEffects.None ? rotation : null;
        }
    }

    public int DragEnter(nint data, uint keys, Win32.Point point, uint* effect)
    {
        if (effect == null)
        {
            return WindowsOle.InvalidPointer;
        }

        var allowed = ReadEffects(effect);
        try
        {
            End();
            if (surface.Handle != 0 && surface.Visible && data != 0)
            {
                if (platform.ToolboxData(data) is { } local)
                {
                    _offer = local;
                    _session = platform.NextDragSession();
                    *effect = (uint)Route(DragInputKind.Enter, local, keys, point, allowed);
                    return 0;
                }
                var files = WindowsOle.Offers(data, WindowsOle.FileDrop);
                var text = !files && WindowsOle.Offers(data, WindowsOle.UnicodeText);
                if (files || text)
                {
                    if (text && surface.ActiveTextDrag is { } source && source.Matches(data)) { _localText = source; }
                    _offer = DragData.Announced(text, files);
                    _session = platform.NextDragSession();
                    *effect = (uint)Route(DragInputKind.Enter, _offer, keys, point, allowed);
                }
            }

            return 0;
        }
        catch (Exception error)
        {
            *effect = 0;
            return Fail(error);
        }
    }

    public int DragOver(uint keys, Win32.Point point, uint* effect)
    {
        if (effect == null)
        {
            return WindowsOle.InvalidPointer;
        }

        var allowed = ReadEffects(effect);
        try
        {
            if (_offer is { } offer && surface.Handle != 0)
            {
                *effect = (uint)Route(DragInputKind.Over, offer, keys, point, allowed);
            }

            return 0;
        }
        catch (Exception error)
        {
            *effect = 0;
            return Fail(error);
        }
    }

    public int DragLeave()
    {
        try
        {
            End();
            return 0;
        }
        catch (Exception error)
        {
            return Fail(error);
        }
    }

    public int Drop(nint data, uint keys, Win32.Point point, uint* effect)
    {
        if (effect == null)
        {
            return WindowsOle.InvalidPointer;
        }

        var allowed = ReadEffects(effect);
        var negotiated = _accepted & allowed;
        SynchronousDrop? arrival = null;
        try
        {
            if (_offer is { } offer && negotiated != DragEffects.None && surface.Handle != 0 && data != 0 &&
                MatchesDrop(data, keys, point) && ReadDrop(data, offer) is { } payload)
            {
                arrival = new SynchronousDrop();
                RouteDrop(payload, keys, point, allowed, negotiated, arrival);
                if (arrival.Close())
                {
                    *effect = (uint)negotiated;
                    Clear();
                }
            }

            End();
            return 0;
        }
        catch (Exception error)
        {
            var failure = Fail(error);
            if (arrival is { Started: true })
            {
                *effect = (uint)negotiated;
                return 0;
            }

            return failure;
        }
        finally
        {
            _ = arrival?.Close();
        }
    }

    private DragData? ReadDrop(nint data, DragData offer) => offer.Toolbox is not null
        ? ReferenceEquals(platform.ToolboxData(data), offer) ? offer : null
        : WindowsOleData.Read(data, offer.HasFiles);

    private bool MatchesDrop(nint data, uint keys, Win32.Point point)
    {
        bool shift = WindowsOle.Modifiers(keys) == KeyModifiers.Shift;
        if (_localText is not { } source) { return !shift || surface.ActiveTextDrag is null; }
        if (!source.Matches(data)) { return false; }
        return shift
            ? _acceptedRotation is not null && ReferenceEquals(_acceptedRotation, _offeredRotation) &&
                point.X == _point.X && point.Y == _point.Y
            : _offeredRotation is null;
    }

    private void RouteDrop(
        DragData payload, uint keys, Win32.Point point, DragEffects allowed, DragEffects negotiated, SynchronousDrop arrival)
    {
        _ = Win32.ScreenToClient(surface.Handle, ref point);
        events.Drag(new DragInput(_session, DragInputKind.Drop, surface.LogicalPoint(point), payload, allowed,
            WindowsOle.Modifiers(keys), negotiated, Arrival: arrival, LocalTextRotation: _acceptedRotation));
        platform.PumpOlePass();
    }

    private DragEffects Route(DragInputKind kind, DragData offer, uint keys, Win32.Point point, DragEffects allowed)
    {
        _point = point;
        _keys = keys;
        _ = Win32.ScreenToClient(surface.Handle, ref point);
        var mods = WindowsOle.Modifiers(keys);
        if (mods == KeyModifiers.Shift && _localText is null && surface.ActiveTextDrag is not null) { allowed = DragEffects.None; }
        if (_localText is { } source)
        {
            _accepted = DragEffects.None;
            _acceptedRotation = null;
            _offeredRotation = null;
            if (mods == KeyModifiers.Shift)
            {
                var session = _session;
                LocalTextRotation? ticket = null;
                ticket = new(source.Source, () => source.IsCurrent && _session == session &&
                    ReferenceEquals(_offeredRotation, ticket) && ReferenceEquals(_acceptedRotation, ticket), sameEditorOnly: true);
                _offeredRotation = ticket;
            }
        }
        events.Drag(new DragInput(_session, kind, surface.LogicalPoint(point), offer, allowed, mods,
            DragEffects.None, WindowsOle.Suggested(allowed, mods), LocalTextRotation: _offeredRotation));
        platform.PumpOlePass();
        return _accepted & allowed;
    }

    private void End()
    {
        if (_offer is { } offer && surface.Handle != 0)
        {
            var ended = _session;
            var point = _point;
            _ = Win32.ScreenToClient(surface.Handle, ref point);
            var modifiers = WindowsOle.Modifiers(_keys);
            Clear();
            events.Drag(new DragInput(ended, DragInputKind.Leave, surface.LogicalPoint(point), offer,
                DragEffects.None, modifiers, DragEffects.None));
            platform.PumpOlePass();
        }
        else
        {
            Clear();
        }
    }

    private void Clear()
    {
        _session = default;
        _offer = null;
        _localText = null;
        _offeredRotation = null;
        _acceptedRotation = null;
        _accepted = DragEffects.None;
    }

    private int Fail(Exception error)
    {
        Clear();
        platform.RecordCallbackFailure(error);
        return unchecked((int)0x8000ffff);
    }

    private static DragEffects ReadEffects(uint* effect)
    {
        var allowed = (DragEffects)(*effect & 7);
        *effect = 0;
        return allowed;
    }
}
