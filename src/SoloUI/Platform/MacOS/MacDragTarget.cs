using System.Drawing;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed class MacDragTarget(MacPlatform platform, MacSurface surface, ISurfaceEvents events)
{
    private DragSessionId _session;
    private nint _sequence;
    private DragData? _offer;
    private DragEffects _accepted;
    private DragEffects _allowed;
    private PointF _position;
    private KeyModifiers _modifiers;

    internal bool AcknowledgedDrop { get; private set; }

    internal bool CanPerform => _offer is not null && _accepted != DragEffects.None;

    internal nuint Enter(nint info)
    {
        Retire();
        if (info == 0) { return 0; }
        nint pasteboard = Get(info, Selector("draggingPasteboard"));
        _offer = platform.LocalDragData(Get(info, Selector("draggingSource"))) ?? MacDragPasteboard.Read(pasteboard, false);
        if (_offer is null) { return 0; }
        _session = platform.NextDragSession();
        _sequence = Get(info, Selector("draggingSequenceNumber"));
        return Route(info, DragInputKind.Enter);
    }

    internal nuint Update(nint info) => Matches(info) ? Route(info, DragInputKind.Over) : 0;

    internal void Exit(nint info)
    {
        if (info == 0 || Matches(info)) { Retire(); }
    }

    private bool Matches(nint info) => _offer is not null && info != 0 && _sequence == Get(info, Selector("draggingSequenceNumber"));

    private nuint Route(nint info, DragInputKind kind)
    {
        var offer = _offer;
        if (offer is null) { return 0; }
        ReadState(info);
        events.Drag(new(_session, kind, _position, offer, _allowed, _modifiers, DragEffects.None));
        platform.RunNativePass();
        return _offer is null ? 0 : MacDragSource.ToNative(_accepted & _allowed);
    }

    private void ReadState(nint info)
    {
        _position = surface.LocalPoint(Point(info, Selector("draggingLocation")));
        _allowed = MacDragSource.FromNative((nuint)Get(info, Selector("draggingSourceOperationMask")));
        _modifiers = MacKeys.Modifiers((nuint)Get(Class("NSEvent"), Selector("modifierFlags")));
    }

    internal void Accept(DragSessionId session, DragEffects effect)
    {
        if (_session == session) { _accepted = effect; }
    }

    internal bool Drop(nint info)
    {
        AcknowledgedDrop = false;
        if (!Matches(info) || !CanPerform) { return false; }
        ReadState(info);
        var effect = _accepted & _allowed;
        if (effect == DragEffects.None) { Retire(); return false; }
        nint pasteboard = Get(info, Selector("draggingPasteboard"));
        var data = platform.LocalDragData(Get(info, Selector("draggingSource"))) ?? MacDragPasteboard.Read(pasteboard, true);
        if (data is null) { Retire(); return false; }
        var arrival = new SynchronousDrop();
        try
        {
            events.Drag(new(_session, DragInputKind.Drop, _position, data, _allowed, _modifiers, effect, Arrival: arrival));
            platform.RunNativePass();
        }
        finally
        {
            AcknowledgedDrop = arrival.Close();
            if (AcknowledgedDrop) { Clear(); }
            else { Retire(); }
        }
        return AcknowledgedDrop;
    }

    internal void Retire()
    {
        if (_offer is { } offer)
        {
            var input = new DragInput(_session, DragInputKind.Leave, _position, offer, _allowed, _modifiers, DragEffects.None);
            Clear();
            events.Drag(input);
        }
    }

    internal void Clear()
    {
        _session = default;
        _sequence = 0;
        _offer = null;
        _accepted = DragEffects.None;
    }
}