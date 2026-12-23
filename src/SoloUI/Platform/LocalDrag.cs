using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform;

/// <summary>What a backend supplies to a drag the application carries between its own surfaces.</summary>
internal interface ILocalDragHost<TSurface> where TSurface : class
{
    /// <summary>Issues the session of the drag over a surface it has just entered.</summary>
    DragSessionId NextDragSession();

    /// <summary>Whether <paramref name="surface"/> is still shown and routing input, so a drop may be sent to it.</summary>
    bool ReceivesDrop(TSurface surface);

    /// <summary>Queues <paramref name="input"/> for <paramref name="surface"/>, unless the surface is gone.</summary>
    void DeliverDrag(TSurface surface, in DragInput input);

    /// <summary>Runs the queued input before returning, where the backend can; elsewhere the answers arrive later.</summary>
    void SettleDrag();

    /// <summary>Shows on <paramref name="source"/> whether the place under the drag accepts it.</summary>
    void ShowDragEffect(TSurface source, DragEffects accepted);

    /// <summary>Retires what the backend began for the drag from <paramref name="source"/>.</summary>
    void EndDrag(TSurface source);
}

/// <summary>
/// A drag the application carries itself, where the system offers none for the gesture: in a page, or from a finger on a
/// system whose own drag follows only the mouse. The backend reports where the contact is; the surface under it hears
/// enter, over, leave and drop exactly as from a system drag, and its window decides whether the drop is taken.
/// </summary>
internal sealed class LocalDrag<TSurface>(
    ILocalDragHost<TSurface> host, TSurface source, DragData data, DragEffects allowed, bool settlesDrop)
    where TSurface : class
{
    private readonly TaskCompletionSource<Result<DragEffects, PlatformException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TSurface? _target;
    private DragSessionId _session;
    private PointF _position;
    private KeyModifiers _modifiers;
    private DragEffects _accepted;
    private SynchronousDrop? _arrival;
    private bool _dropped, _finished;

    internal TSurface Source => source;
    internal ValueTask<Result<DragEffects, PlatformException>> Completion => new(_completion.Task);

    // Until the drop only the kinds of data are announced, as a system drag does; a toolbox item is known all along.
    private DragData Offer => data.Toolbox is null ? DragData.Announced(data.HasText, data.HasFiles) : data;

    /// <summary>
    /// Moves the drag to <paramref name="point"/> of <paramref name="target"/>, or off every surface, and ends it on release.
    /// </summary>
    internal void Route(TSurface? target, PointF point, KeyModifiers modifiers, bool release)
    {
        if (_finished || _dropped) { return; }
        if (target != _target)
        {
            Leave();
            if (target is not null)
            {
                _target = target;
                _session = host.NextDragSession();
                Hover(target, DragInputKind.Enter, point, modifiers);
            }
        }
        // Edge case: a release where the drag already is repeats no hover; the last answer stands for it.
        else if (target is not null && (_position != point || _modifiers != modifiers))
        {
            Hover(target, DragInputKind.Over, point, modifiers);
        }
        host.SettleDrag();
        if (!release || _finished) { return; }
        // A hover not yet answered leaves the earlier answer in place. The window refuses a drop whose effect or control
        // is not the one it last accepted, so a late answer can only refuse, never move the drop elsewhere.
        if (_target is not { } recipient || _accepted == DragEffects.None || !host.ReceivesDrop(recipient))
        {
            Finish(DragEffects.None);
            return;
        }

        _dropped = true;
        var arrival = _arrival = settlesDrop ? new SynchronousDrop() : null;
        host.DeliverDrag(recipient, new(_session, DragInputKind.Drop, point, data, allowed, modifiers, _accepted, Arrival: arrival));
        // Without a settling pass the window reports the outcome through CompleteDrop.
        if (arrival is null) { return; }
        try { host.SettleDrag(); }
        finally
        {
            bool delivered = arrival.Close();
            if (!_finished) { Finish(delivered ? _accepted : DragEffects.None); }
        }
    }

    /// <summary>Records the answer of <paramref name="target"/> to the hover of <paramref name="session"/>.</summary>
    internal void Accept(TSurface target, DragSessionId session, DragEffects effect)
    {
        if (_finished || _dropped || _target != target || _session != session) { return; }
        effect &= allowed;
        // Edge case: an answer naming several effects, or one not offered, accepts nothing.
        _accepted = effect is DragEffects.Copy or DragEffects.Move or DragEffects.Link ? effect : DragEffects.None;
        host.ShowDragEffect(source, _accepted);
    }

    /// <summary>Ends the drag with the outcome of the drop sent to <paramref name="target"/>.</summary>
    internal void CompleteDrop(TSurface target, DragSessionId session, bool delivered)
    {
        if (_dropped && _target == target && _session == session) { Finish(delivered ? _accepted : DragEffects.None); }
    }

    /// <summary>Ends the drag without a drop if <paramref name="surface"/> is its source or the surface under it.</summary>
    internal void Retire(TSurface surface)
    {
        if (surface == source || surface == _target) { Finish(DragEffects.None); }
    }

    /// <summary>
    /// Ends the drag without a drop at the user's wish. Edge case: once the drop is sent its target decides the outcome,
    /// so a cancel arriving after the release changes nothing.
    /// </summary>
    internal void Cancel()
    {
        if (!_dropped) { Finish(DragEffects.None); }
    }

    /// <summary>Ends the drag: with no effect the place under it is left and a drop already sent is refused.</summary>
    private void Finish(DragEffects effect)
    {
        if (_finished) { return; }
        _finished = true;
        if (effect == DragEffects.None)
        {
            _arrival?.Refuse();
            Leave();
        }
        host.EndDrag(source);
        _completion.SetResult(new(effect));
    }

    private void Hover(TSurface target, DragInputKind kind, PointF point, KeyModifiers modifiers)
    {
        _position = point;
        _modifiers = modifiers;
        host.DeliverDrag(target, new(_session, kind, point, Offer, allowed, modifiers, DragEffects.None));
    }

    private void Leave()
    {
        if (_target is { } target)
        {
            host.DeliverDrag(target, new(_session, DragInputKind.Leave, _position, Offer, allowed, _modifiers, DragEffects.None));
        }
        _target = null;
        _accepted = DragEffects.None;
        host.ShowDragEffect(source, DragEffects.None);
    }
}
