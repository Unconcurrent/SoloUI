using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed class WaylandDragTarget : IDisposable
{
    private static long _nextSession;
    private readonly WaylandSeatContext _context;
    private readonly WaylandInputSurface _surface;
    private readonly WaylandDataOffer _offer;
    private readonly uint _serial;
    private readonly DragData _announcement;
    private LinuxPipeTransfer? _transfer;
    private DragEffects _accepted;
    private DragEffects _dropEffect;
    private PointF _position;
    private bool _delivered;

    internal WaylandDragTarget(WaylandSeatContext context, WaylandInputSurface surface,
        WaylandDataOffer offer, uint serial, PointF position)
    {
        _context = context;
        _surface = surface;
        _offer = offer;
        _serial = serial;
        _position = position;
        _announcement = DragData.Announced(!offer.HasFiles && offer.HasText, offer.HasFiles);
        long token = Interlocked.Increment(ref _nextSession);
        if (token == 0)
        {
            token = Interlocked.Increment(ref _nextSession);
        }

        Session = new(token);
        _offer.ActionsChanged = OfferChanged;
    }

    internal DragSessionId Session { get; }

    internal nint Surface => _surface.Handle;

    internal nint OfferHandle => _offer.Handle;

    internal bool Dropped { get; private set; }

    internal bool Finished { get; private set; }

    internal void Enter() => Emit(DragInputKind.Enter, _announcement);

    internal void Motion(PointF position)
    {
        if (!Dropped && !Finished)
        {
            _position = position;
            Emit(DragInputKind.Over, _announcement);
        }
    }

    private void OfferChanged()
    {
        if (!Dropped && !Finished)
        {
            Emit(DragInputKind.Over, _announcement);
        }
    }

    internal void Accept(DragEffects effect)
    {
        if (!Dropped && !Finished)
        {
            _accepted = _offer.Accept(_serial, effect);
        }
    }

    internal void Drop()
    {
        if (Dropped || Finished)
        {
            return;
        }

        Dropped = true;
        // A move is never inferred from a Drop handler or modifier prediction.
        // The accepted target effect must also be the compositor's final action.
        _dropEffect = _accepted == _offer.Selected ? _accepted : DragEffects.None;
        if (_dropEffect == DragEffects.None)
        {
            Emit(DragInputKind.Leave, _announcement);
            Dispose();
            return;
        }

        var started = _offer.StartReadDrop();
        if (started.IsSuccess)
        {
            _transfer = started.Value;
        }
        else
        {
            Emit(DragInputKind.Leave, _announcement);
            Dispose();
        }
    }

    internal void Pump()
    {
        if (Finished || _transfer is not { } transfer)
        {
            return;
        }

        var pending = transfer.Completion;
        if (pending.IsCompletedSuccessfully)
        {
            var result = pending.Result;
            _transfer = null;
            transfer.Dispose();
            if (result.IsSuccess)
            {
                var data = LinuxDataPayload.Decode(result.Value, _offer.HasFiles);
                if (data.IsSuccess)
                {
                    _delivered = true;
                    Emit(DragInputKind.Drop, data.Value);
                    return;
                }
            }

            // Transfer failures refuse the drop, leaving the source data intact.
            Emit(DragInputKind.Leave, _announcement);
            Dispose();
        }
    }

    internal void Leave()
    {
        // Wayland sends leave after drop too. That does not cancel its pending
        // data transfer or the target route that still owes CompleteDrop.
        if (!Dropped && !Finished)
        {
            Emit(DragInputKind.Leave, _announcement);
            Dispose();
        }
    }

    internal void CompleteDrop(bool accept)
    {
        if (!Finished && Dropped && _delivered)
        {
            var failures = default(CleanupFailures);
            if (accept)
            {
                failures.Capture(_offer, static offer => offer.Finish());
            }

            failures.Capture(this, static target => target.Dispose());
            failures.ThrowIfAny();
        }
    }

    private void Emit(DragInputKind kind, DragData data)
    {
        var input = new DragInput(Session, kind, _position, data, _offer.Allowed, _context.Modifiers,
            kind == DragInputKind.Drop ? _dropEffect : DragEffects.None,
            kind is DragInputKind.Enter or DragInputKind.Over ? _offer.Selected & _offer.Allowed : DragEffects.None);
        _surface.Events.Drag(input);
    }

    public void Dispose()
    {
        if (!Finished)
        {
            Finished = true;
            // No sink here: owner disposal and old-session retirement may occur
            // outside Wait. The core owns routed leave/cancellation cleanup.
            _offer.ActionsChanged = null;
            _transfer?.Dispose();
            _transfer = null;
            _offer.Dispose();
        }
    }
}
