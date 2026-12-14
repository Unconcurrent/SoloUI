using SoloUI.Input;

namespace SoloUI;

/// <content>Drag and drop: accepting drops and starting drags.</content>
public abstract partial class Control
{
    private bool? _allowDrop;
    private HandlerList<DragEventArgs> _dragEnter;
    private HandlerList<DragEventArgs> _dragOver;
    private HandlerList<DragEventArgs> _dragLeave;
    private HandlerList<DragEventArgs> _dragDrop;

    /// <summary>Occurs when a drag enters the control or one of its descendants. Does not bubble.</summary>
    public event UIHandler<DragEventArgs>? DragEnter
    {
        add
        {
            VerifyMutable();
            _dragEnter.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _dragEnter.Remove(value);
        }
    }

    /// <summary>Occurs when a drag moves over the control, after DragEnter; bubbles to parents that accept drops.</summary>
    public event UIHandler<DragEventArgs>? DragOver
    {
        add
        {
            VerifyMutable();
            _dragOver.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _dragOver.Remove(value);
        }
    }

    /// <summary>Occurs when a drag leaves the control and all its descendants, or is cancelled. Does not bubble.</summary>
    public event UIHandler<DragEventArgs>? DragLeave
    {
        add
        {
            VerifyMutable();
            _dragLeave.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _dragLeave.Remove(value);
        }
    }

    /// <summary>Occurs when data is dropped on the control; bubbles to parents that accept drops.</summary>
    public event UIHandler<DragEventArgs>? DragDrop
    {
        add
        {
            VerifyMutable();
            _dragDrop.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _dragDrop.Remove(value);
        }
    }

    /// <summary>Gets or sets whether the control receives drag events and can accept drops. False by default.</summary>
    /// <remarks>
    /// A disabled control receives none and hides those it covers, as for the pointer. An explicit false also
    /// disables the built-in text drop on controls that provide it. The unset value leaves built-in behavior enabled.
    /// </remarks>
    public bool AllowDrop
    {
        get => _allowDrop ?? false;
        set => SetAllowDropRequest(value);
    }

    internal bool AllowsStockDrop => _allowDrop != false;

    private void SetAllowDropRequest(bool? value)
    {
        if (!Set(ref _allowDrop, value, Affects.None)) { return; }
        if (value != true) { Surface?.Router.RevalidateDragAcceptance(); }
        NotifyDesignDropCapabilityChanged();
    }

    internal void NotifyDesignDropCapabilityChanged() => _window?.ActiveDesignSurface?.DropCapabilityChanged?.Invoke(this);

    /// <summary>
    /// Starts dragging <paramref name="data"/> from a live pointer handler or a composed behavior's current drag claim.
    /// </summary>
    /// <param name="e">The pointer event being handled; the drag continues its press.</param>
    /// <param name="data">The data to drag.</param>
    /// <param name="allowedEffects">The effects the drop target may choose from.</param>
    /// <returns>The completed session effect, including None if cancelled, or the platform's refusal to start.</returns>
    /// <remarks>
    /// The pointer event being handled counts as handled at once: it stops bubbling and pointer capture ends. The drag
    /// runs between turns, so awaiting the result inside the handler is safe; the code after the await runs as a new turn.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="e"/> is not the event of the window's current, still running pointer route with a button held, this
    /// control is not on that route or cannot take input, or another drag from the window is running.
    /// </exception>
    public ValueTask<Result<DragEffects, PlatformException>> DoDragDropAsync(
        PointerEventArgs e, DragData data, DragEffects allowedEffects)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(data);
        VerifyMutable();
        if (_surface is not { } surface)
        {
            throw new InvalidOperationException("A drag starts only from a control in a shown window.");
        }

        return surface.Router.StartDrag(this, e, data, allowedEffects);
    }

    /// <summary>Handles a drag entering, before the <see cref="DragEnter"/> event.</summary>
    /// <param name="e">The event arguments; set <see cref="DragEventArgs.Effect"/> to accept the drop.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnDragEnter(DragEventArgs e) => default;

    /// <summary>Handles a drag moving over the control, before the <see cref="DragOver"/> event.</summary>
    /// <param name="e">The event arguments; set <see cref="DragEventArgs.Effect"/> to accept the drop.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnDragOver(DragEventArgs e) => default;

    /// <summary>Handles a drag leaving, before the <see cref="DragLeave"/> event.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnDragLeave(DragEventArgs e) => default;

    /// <summary>Handles a drop, before the <see cref="DragDrop"/> event.</summary>
    /// <param name="e">The event arguments, with the dropped data.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnDragDrop(DragEventArgs e) => default;

    /// <summary>Delivers a drag event: the override, then the public event while the delivery is live.</summary>
    /// <remarks>
    /// The public event starts only while the delivery is live and the control still accepts drops, checked after the
    /// override completes, at once or after an await.
    /// </remarks>
    internal ValueTask DeliverDragAsync(DragRouteKind kind, DragEventArgs e, DeliveryStamp stamp)
    {
        if (kind == DragRouteKind.Leave)
        {
            return DeliverDragLeaveAsync(e, stamp);
        }

        stamp = stamp with { Attachment = _attachment };
        return kind switch
        {
            DragRouteKind.Enter => DeliverAccepting(OnDragEnter(e), _dragEnter, e, stamp),
            DragRouteKind.Over => DeliverAccepting(OnDragOver(e), _dragOver, e, stamp),
            DragRouteKind.Drop => DeliverAccepting(OnDragDrop(e), _dragDrop, e, stamp),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown drag route."),
        };
    }

    private ValueTask DeliverAccepting(ValueTask pending, HandlerList<DragEventArgs> handlers, DragEventArgs e, DeliveryStamp stamp)
    {
        if (!pending.IsCompletedSuccessfully)
        {
            return DeliverAcceptingLaterAsync(pending, handlers, e, stamp);
        }

        _ = pending.AsTask();
        return e.Handled || !AcceptsDrag(stamp) ? default : handlers.RaiseRoutedAsync(this, e, stamp);
    }

    private async ValueTask DeliverAcceptingLaterAsync(
        ValueTask pending, HandlerList<DragEventArgs> handlers, DragEventArgs e, DeliveryStamp stamp)
    {
        await pending;
        if (!e.Handled && AcceptsDrag(stamp))
        {
            await handlers.RaiseRoutedAsync(this, e, stamp);
        }
    }

    private bool AcceptsDrag(DeliveryStamp stamp) => IsLive(stamp) && AllowDrop;

    /// <summary>
    /// Delivers a drag leave: the override, then the public event. A leave balances an earlier enter, so it reaches a
    /// control still on the delivery's window even when hidden or disabled since, while its route is current.
    /// </summary>
    internal ValueTask DeliverDragLeaveAsync(DragEventArgs e, DeliveryStamp stamp)
    {
        stamp = stamp with { Attachment = _attachment };
        var pending = OnDragLeave(e);
        if (!pending.IsCompletedSuccessfully)
        {
            return DragLeaveLaterAsync(pending, e, stamp);
        }

        _ = pending.AsTask();
        return OwnsLeave(stamp) ? _dragLeave.RaiseRoutedAsync(this, e, stamp) : default;
    }

    private async ValueTask DragLeaveLaterAsync(ValueTask pending, DragEventArgs e, DeliveryStamp stamp)
    {
        await pending;
        if (OwnsLeave(stamp))
        {
            await _dragLeave.RaiseRoutedAsync(this, e, stamp);
        }
    }

    private bool OwnsLeave(DeliveryStamp stamp) =>
        _surface == stamp.Surface && _attachment == stamp.Attachment && stamp.Surface.Router.IsCurrent(stamp.Route);

    /// <summary>Drops the drag subscriptions, as disposal requires of the framework.</summary>
    private void ReleaseDragState()
    {
        _dragEnter = default;
        _dragOver = default;
        _dragLeave = default;
        _dragDrop = default;
    }
}

/// <summary>Which drag route is delivered.</summary>
internal enum DragRouteKind
{
    Enter,
    Over,
    Leave,
    Drop,
}
