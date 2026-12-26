using System.Drawing;
using SoloUI.Input;

namespace SoloUI;

/// <content>Input: the routed pointer, wheel and key events, the interaction flags and focus.</content>
public abstract partial class Control
{
    private InteractionFlags _flags;
    private Press? _activation;
    private Cursor? _cursor;
    private bool? _focusable;
    private bool? _tabStop;
    private bool? _pointerFocusable;
    private int? _tabIndex;
    private HandlerList<PointerEventArgs> _pointerDown;
    private HandlerList<PointerEventArgs> _pointerMove;
    private HandlerList<PointerEventArgs> _pointerUp;
    private HandlerList<PointerEventArgs> _pointerEnter;
    private HandlerList<PointerEventArgs> _pointerLeave;
    private HandlerList<WheelEventArgs> _wheel;
    private HandlerList<KeyEventArgs> _keyDown;
    private HandlerList<KeyEventArgs> _keyUp;

    /// <summary>Occurs when a pointer button is pressed over the control, after <see cref="OnPointerDown"/>, then bubbles.</summary>
    public event UIHandler<PointerEventArgs>? PointerDown
    {
        add
        {
            VerifyMutable();
            _pointerDown.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _pointerDown.Remove(value);
        }
    }

    /// <summary>Occurs when the pointer moves over the control, or anywhere while the control holds capture, then bubbles.</summary>
    public event UIHandler<PointerEventArgs>? PointerMove
    {
        add
        {
            VerifyMutable();
            _pointerMove.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _pointerMove.Remove(value);
        }
    }

    /// <summary>Occurs when a pointer button is released over the control or while it holds capture, then bubbles.</summary>
    public event UIHandler<PointerEventArgs>? PointerUp
    {
        add
        {
            VerifyMutable();
            _pointerUp.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _pointerUp.Remove(value);
        }
    }

    /// <summary>Occurs when the pointer enters the control or one of its descendants. Does not bubble.</summary>
    public event UIHandler<PointerEventArgs>? PointerEnter
    {
        add
        {
            VerifyMutable();
            _pointerEnter.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _pointerEnter.Remove(value);
        }
    }

    /// <summary>Occurs when the pointer leaves the control and all of its descendants. Does not bubble.</summary>
    public event UIHandler<PointerEventArgs>? PointerLeave
    {
        add
        {
            VerifyMutable();
            _pointerLeave.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _pointerLeave.Remove(value);
        }
    }

    /// <summary>Occurs when the wheel or touchpad scrolls over the control, then bubbles.</summary>
    public event UIHandler<WheelEventArgs>? Wheel
    {
        add
        {
            VerifyMutable();
            _wheel.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _wheel.Remove(value);
        }
    }

    /// <summary>Occurs when a key is pressed or repeated while the control or a descendant has focus, then bubbles.</summary>
    public event UIHandler<KeyEventArgs>? KeyDown
    {
        add
        {
            VerifyMutable();
            _keyDown.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _keyDown.Remove(value);
        }
    }

    /// <summary>Occurs when a key is released while the control or a descendant has focus, then bubbles.</summary>
    public event UIHandler<KeyEventArgs>? KeyUp
    {
        add
        {
            VerifyMutable();
            _keyUp.Add(value);
        }
        remove
        {
            VerifyOwnerThread();
            _keyUp.Remove(value);
        }
    }

    /// <summary>Gets or sets the control's place in Tab order among its siblings; <see langword="null"/> keeps tree order.</summary>
    /// <remarks>
    /// Siblings with a TabIndex come first, in ascending order, then the others, ties in tree order. The order is scoped per
    /// parent, so a container's controls stay together.
    /// </remarks>
    public int? TabIndex
    {
        get => _tabIndex;
        set
        {
            if (Set(ref _tabIndex, value, Affects.None)) { NotifyDesignInputEligibilityChanged(); }
        }
    }

    /// <summary>Gets or sets whether Tab reaches the control when it can take focus.</summary>
    public bool TabStop
    {
        get => _tabStop ?? DefaultTabStop;
        set => SetTabStop(value);
    }

    /// <summary>Restores the control type's default Tab participation.</summary>
    public void ResetTabStop() => SetTabStop(null);

    /// <summary>Gets whether this type takes a Tab stop without a local declaration.</summary>
    protected virtual bool DefaultTabStop => true;

    private void SetTabStop(bool? value)
    {
        if (Set(ref _tabStop, value, Affects.None)) { NotifyDesignInputEligibilityChanged(); }
    }

    /// <summary>Gets or sets whether the control can take keyboard focus.</summary>
    public bool Focusable
    {
        get => _focusable ?? DefaultFocusable;
        set => SetFocusability(value);
    }

    /// <summary>Restores the control's default focus eligibility.</summary>
    public void ResetFocusable() => SetFocusability(null);

    /// <summary>Gets whether the control takes focus without a local declaration.</summary>
    protected virtual bool DefaultFocusable => HasActivation;

    private void SetFocusability(bool? value)
    {
        if (!Set(ref _focusable, value, Affects.None)) { return; }
        if (!Focusable) { _surface?.RevalidateFocus(); }
        NotifyDesignDropCapabilityChanged();
        NotifyDesignInputEligibilityChanged();
    }

    /// <summary>Gets or sets the context menu entry the framework opens for this control, or null.</summary>
    internal IContextMenu? ContextMenuEntry { get; set; }

    private Controls.TextContextMenu? _builtInTextMenu;
    private bool _presentationHidden;

    internal void SetPresentationHidden(bool hidden)
    {
        if (_presentationHidden != hidden)
        {
            _presentationHidden = hidden;
            if (hidden)
            {
                _surface?.RevalidateFocus();
            }
        }
    }

    internal bool HasImplicitTextContextMenu =>
        SelectionBoundary != TextSelectionBoundary.Disabled && GetCapability<SoloUI.Text.ICopyTarget>() is not null;

    internal uint ContextMenuRevision { get; private set; }

    internal IContextMenu? RoutedContextMenu => ContextMenuEntry ??
        (HasImplicitTextContextMenu ? _builtInTextMenu ??= new Controls.TextContextMenu() : null);

    /// <summary>
    /// Gets or sets the menu opened for this control on a right-click, the Menu key or Shift+F10 (section 19), or null. One
    /// menu may serve several controls.
    /// </summary>
    /// <exception cref="ObjectDisposedException">Set after the control was disposed.</exception>
    public Controls.ContextMenu? ContextMenu
    {
        get => ContextMenuEntry as Controls.ContextMenu;
        set
        {
            VerifyMutable();
            value?.VerifyPartOwnerAccess();
            if (!ReferenceEquals(ContextMenuEntry, value))
            {
                ContextMenu?.RemoveReference(this);
                ContextMenuEntry = value;
                value?.AddReference(this);
                ContextMenuRevision++;
                _window?.ActiveDesignSurface?.ContextMenuChanged?.Invoke(this);
            }
        }
    }

    /// <summary>Gets or sets the pointer image over the control; <see langword="null"/> inherits the parent's effective cursor.</summary>
    /// <remarks>The window's root default is the arrow. A control whose parts need different cursors overrides CursorAt.</remarks>
    public Cursor? Cursor
    {
        get => _cursor;
        set
        {
            if (Set(ref _cursor, value, Affects.None) && _surface is { } surface)
            {
                surface.Router.CursorChanged(this);
                surface.Owner.ActiveDesignSurface?.CursorChanged?.Invoke(this);
            }
        }
    }

    /// <summary>Gets whether the control has keyboard focus in its window.</summary>
    public bool IsFocused
    {
        get { ObserveFocus(); return (_flags & InteractionFlags.Focused) != 0; }
    }

    /// <summary>Gets or sets whether a plain pointer press may give this control content focus.</summary>
    public bool PointerFocusable
    {
        get => _pointerFocusable ?? DefaultPointerFocusable;
        set => SetPointerFocusability(value);
    }

    /// <summary>Restores the default pointer focus behavior.</summary>
    public void ResetPointerFocusable() => SetPointerFocusability(null);

    private void SetPointerFocusability(bool? value)
    {
        if (Set(ref _pointerFocusable, value, Affects.None)) { NotifyDesignInputEligibilityChanged(); }
    }

    private void NotifyDesignInputEligibilityChanged() => _window?.ActiveDesignSurface?.InputEligibilityChanged?.Invoke(this);

    /// <summary>Gets whether a plain pointer press focuses this type without a local declaration.</summary>
    protected virtual bool DefaultPointerFocusable => true;

    /// <summary>Gets whether this control currently receives keyboard input.</summary>
    public bool HasKeyboardFocus
    {
        get
        {
            ObserveFocus();
            return _surface is { HoldsKeyboard: true, Owner.ActiveDesignSurface: null } surface && surface.KeyboardRecipient == this;
        }
    }

    /// <summary>Routes keyboard input to this command navigator while preserving content focus.</summary>
    /// <returns>Whether keyboard routing was acquired.</returns>
    protected bool BeginKeyboardNavigation()
    {
        VerifyMutable();
        return _surface?.SetKeyboardNavigator(this) == true;
    }

    /// <summary>Ends this control's transient keyboard navigation.</summary>
    protected void EndKeyboardNavigation()
    {
        VerifyOwnerThread();
        _surface?.EndKeyboardNavigation(this);
    }


    /// <summary>Gets whether the pointer is over the control or one of its descendants.</summary>
    public bool IsPointerOver
    {
        get
        {
            ObserveHover();
            return (_flags & InteractionFlags.Hovered) != 0;
        }
    }

    internal virtual void PointerModifiersChanged(PointF position, KeyModifiers modifiers) { }

    /// <summary>Gets whether the control and every ancestor are visible.</summary>
    internal bool IsVisibleInTree
    {
        get
        {
            for (var control = this; control is not null; control = control._parent)
            {
                if (!control.Visible || control._presentationHidden)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Refuses new framework-owned state, such as an event subscription, once the control is disposed or being disposed,
    /// since its one-time cleanup would never release it. A raise already started still completes.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The control is disposed or being disposed.</exception>
    internal void ThrowIfTerminal() => ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);

    /// <summary>Gets whether the control can receive input now: attached, and visible and enabled with its ancestors.</summary>
    internal bool CanTakeInput => _window is not null && _surface?.AcceptsInput != false && IsEnabledInTree && IsVisibleInTree;

    internal virtual bool KeepsContentFocusOnPress => false;

    internal bool IsInPointerCommandArea()
    {
        for (Control? control = this; control is not null; control = control.Parent)
        {
            if (control.KeepsContentFocusOnPress) { return true; }
        }
        return false;
    }

    /// <summary>Gets whether an activation is attached.</summary>
    internal bool HasActivation => _activation is not null;

    /// <summary>Called when this control becomes the retained focus target.</summary>
    internal virtual void FocusEntered() { }

    /// <summary>Called when retained focus leaves this control and its descendants.</summary>
    internal virtual void FocusLeft()
    {
    }

    /// <summary>Gets the control's position in its window's logical coordinates.</summary>
    internal PointF WindowOrigin { get { ObservePosition("read window origin during paint"); return AbsoluteLogicalOrigin; } }

    /// <summary>Gets whether hit testing may stop at this control; a layout-only wrapper passes hits to what it holds.</summary>
    internal virtual bool IsHitTarget => true;

    /// <summary>Gets whether pointer hit testing passes through this control and all of its children.</summary>
    /// <remarks>Use for transient overlays which must leave the underlying pointer target undisturbed.</remarks>
    protected internal virtual bool IsPointerTransparent => false;

    /// <summary>Gets whether the control can hold focus now: focusable, attached, visible and enabled with its ancestors.</summary>
    internal bool CanHoldFocus => Focusable && CanTakeInput && (IsFocused || !IsInParkedItem());

    internal bool TakesFocusOnlyBySelection => !HasActivation && TextEditing is { TakesFocusOnlyBySelection: true };

    /// <summary>Gives the control keyboard focus in its window.</summary>
    /// <returns><see langword="true"/> when the control now has focus; <see langword="false"/> when it cannot hold focus.</returns>
    public bool Focus()
    {
        VerifyMutable();
        return CanHoldFocus && _surface is { } surface && surface.RequestFocus(this);
    }

    /// <summary>Returns the cursor for <paramref name="localPoint"/>, a point inside the control in its local coordinates.</summary>
    /// <param name="localPoint">The pointer position relative to the control's top-left corner.</param>
    /// <returns>The cursor, or <see langword="null"/> to inherit the parent's effective cursor; by default <see cref="Cursor"/>.</returns>
    /// <remarks>Runs synchronously during cursor resolution; it must not change state.</remarks>
    protected virtual Cursor? CursorAt(PointF localPoint) => _cursor;

    /// <summary>Asks the control for its cursor at a window position, for the router.</summary>
    internal Cursor? CursorAtWindowPoint(PointF windowPoint)
    {
        var origin = WindowOrigin;
        return CursorAt(new PointF(windowPoint.X - origin.X, windowPoint.Y - origin.Y));
    }

    /// <summary>Handles a pointer press before the <see cref="PointerDown"/> event.</summary>
    /// <param name="e">The event arguments; set <see cref="RoutedInputEventArgs.Handled"/> to stop the route.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnPointerDown(PointerEventArgs e) => default;

    /// <summary>Handles a pointer move before the <see cref="PointerMove"/> event.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnPointerMove(PointerEventArgs e) => default;

    /// <summary>Handles a pointer release before the <see cref="PointerUp"/> event.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnPointerUp(PointerEventArgs e) => default;

    /// <summary>Handles a scroll before the <see cref="Wheel"/> event.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnWheel(WheelEventArgs e) => default;

    /// <summary>Handles a key press before the <see cref="KeyDown"/> event.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnKeyDown(KeyEventArgs e) => default;

    /// <summary>Handles a key release before the <see cref="KeyUp"/> event.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A task completing when handling finished.</returns>
    protected virtual ValueTask OnKeyUp(KeyEventArgs e) => default;

    /// <summary>Delivers a pointer event to this control: the override, then the public event.</summary>
    /// <param name="kind">Which pointer route.</param>
    /// <param name="e">The event arguments.</param>
    /// <param name="stamp">The delivery's window and route, taken before any application code runs.</param>
    /// <remarks>
    /// An attached activation sees the event last, only when nothing handled it. Each later stage, the public event and
    /// the activation, starts only while the delivery is still live: the same window and route, on its surface, and the
    /// control still able to take input; checked whether the stage before completed at once or after an await.
    /// </remarks>
    internal ValueTask DeliverPointerAsync(PointerRouteKind kind, PointerEventArgs e, DeliveryStamp stamp)
    {
        stamp = stamp with { Attachment = _attachment };
        e.Invocation = kind is PointerRouteKind.Down or PointerRouteKind.Up
            ? new InvocationContext(this, new System.Drawing.RectangleF(e.WindowPosition, System.Drawing.SizeF.Empty),
                InvocationKind.PointerGesture, stamp)
            : default;
        var delivered = kind switch
        {
            PointerRouteKind.Down => Deliver(OnPointerDown(e), _pointerDown, e, stamp),
            PointerRouteKind.Move => Deliver(OnPointerMove(e), _pointerMove, e, stamp),
            PointerRouteKind.Up => Deliver(OnPointerUp(e), _pointerUp, e, stamp),
            PointerRouteKind.Enter => _pointerEnter.RaiseRoutedAsync(this, e, stamp),
            PointerRouteKind.Leave => _pointerLeave.RaiseRoutedAsync(this, e, stamp),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown pointer route."),
        };
        if (kind is PointerRouteKind.Enter or PointerRouteKind.Leave)
        {
            return delivered;
        }

        if (!delivered.IsCompletedSuccessfully)
        {
            return ActivateAfterAsync(delivered, kind, e, stamp);
        }

        _ = delivered.AsTask();
        return DeliverPointerDefaults(kind, e, stamp);
    }

    /// <summary>
    /// Ends this control's part in a pointer gesture: its text behaviour first, then the control itself, as every end of
    /// capture, release, loss, cancellation or transfer, requires.
    /// </summary>
    internal void EndCapture(SurfaceRoot surface)
    {
        surface.TextSelection.Gesture.CaptureEnded(this);
        TextEditing?.CaptureEnded();
        CaptureEnded();
    }

    /// <summary>Delivers a scroll to this control: the override, then the public event.</summary>
    internal ValueTask DeliverWheelAsync(WheelEventArgs e, DeliveryStamp stamp)
    {
        stamp = stamp with { Attachment = _attachment };
        var delivered = Deliver(OnWheel(e), _wheel, e, stamp);
        if (_composition?.HasInputBehaviors != true)
        {
            return delivered;
        }

        if (!delivered.IsCompletedSuccessfully)
        {
            return WheelDefaultsAfterAsync(delivered, e, stamp);
        }

        _ = delivered.AsTask();
        return DeliverComposedDefaults(e, stamp, pointer: null, isKeyDown: false, InputBehaviorPhase.Gesture);
    }

    /// <summary>
    /// Delivers a key event to this control: the override, then the public event, then the attached shared behaviours,
    /// activation and text.
    /// </summary>
    internal ValueTask DeliverKeyAsync(bool isDown, KeyEventArgs e, DeliveryStamp stamp)
    {
        stamp = stamp with { Attachment = _attachment };
        e.Invocation = new InvocationContext(this, new System.Drawing.RectangleF(WindowOrigin, LocalBounds.Size),
            InvocationKind.Key, stamp);
        var delivered = isDown ? Deliver(OnKeyDown(e), _keyDown, e, stamp) : Deliver(OnKeyUp(e), _keyUp, e, stamp);
        if (_activation is null && TextEditing is null && _composition is null)
        {
            return delivered;
        }

        if (!delivered.IsCompletedSuccessfully)
        {
            return KeyActivateAfterAsync(delivered, isDown, e, stamp);
        }

        _ = delivered.AsTask();
        return DeliverComposedDefaults(e, stamp, pointer: null, isDown, InputBehaviorPhase.Gesture);
    }

    // Whether a delivery may start its next stage: the control is still on the delivery's window and able to take input,
    // and the route it belongs to is still that window's current route on the surface it started on.
    internal bool IsLive(DeliveryStamp stamp) => CanTakeInput && IsAttachedForDelivery(stamp);

    internal bool IsAttachedForDelivery(DeliveryStamp stamp) =>
        _surface == stamp.Surface && _attachment == stamp.Attachment && stamp.Surface.Router.CanDeliver(stamp.Route);

    private ValueTask DeliverPointerDefaults(PointerRouteKind kind, PointerEventArgs args, DeliveryStamp stamp)
    {
        if (!IsLive(stamp))
        {
            return default;
        }

        // Current press feedback still follows motion even when another handler consumed it.
        stamp.Surface.TextSelection.Gesture.Route(this, kind, args);
        if (!args.Handled && IsLive(stamp))
        {
            TextEditing?.OnPointer(kind, args);
        }

        if (kind == PointerRouteKind.Move && args.Handled && IsLive(stamp))
        {
            _activation?.OnPointer(kind, args);
        }

        return DeliverComposedDefaults(args, stamp, kind, isKeyDown: false, InputBehaviorPhase.Gesture);
    }

    private ValueTask DeliverComposedDefaults(RoutedInputEventArgs args, DeliveryStamp stamp,
        PointerRouteKind? pointer, bool isKeyDown, InputBehaviorPhase first)
    {
        for (var phase = first; phase <= InputBehaviorPhase.Scroll && !args.Handled && IsLive(stamp); phase++)
        {
            if (args is KeyEventArgs key && stamp.Surface.FocusEpoch != key.FocusEpoch)
            {
                return default;
            }

            var pending = phase == InputBehaviorPhase.Text && args is KeyEventArgs textKey
                ? ContinueTextDefaults(OfferPhase(phase, args, pointer, isKeyDown), textKey, stamp, isKeyDown)
                : OfferPhase(phase, args, pointer, isKeyDown);

            if (!pending.IsCompletedSuccessfully)
            {
                return ComposedDefaultsAfterAsync(pending, args, stamp, pointer, isKeyDown, phase + 1);
            }

            _ = pending.AsTask();
        }

        return default;
    }

    private ValueTask OfferPhase(InputBehaviorPhase phase, RoutedInputEventArgs args, PointerRouteKind? pointer, bool isDown)
    {
        if (phase == InputBehaviorPhase.Activation && _activation is { } press)
        {
            return OfferActivation(press, args, pointer, isDown);
        }

        return _composition?.InputAt(phase) is { } behavior ? OfferComposedBehavior(behavior, args, pointer, isDown) : default;
    }

    private ValueTask ContinueTextDefaults(ValueTask delivered, KeyEventArgs args, DeliveryStamp stamp, bool isDown)
    {
        if (!delivered.IsCompletedSuccessfully)
        {
            return TextDefaultsAfterAsync(delivered, args, stamp, isDown);
        }

        _ = delivered.AsTask();
        return DeliverSurfaceTextDefault(args, stamp, isDown);
    }

    private async ValueTask TextDefaultsAfterAsync(ValueTask delivered, KeyEventArgs args, DeliveryStamp stamp, bool isDown)
    {
        await delivered;
        await DeliverSurfaceTextDefault(args, stamp, isDown);
    }

    private ValueTask DeliverSurfaceTextDefault(KeyEventArgs args, DeliveryStamp stamp, bool isDown)
    {
        if (args.Handled || !IsLive(stamp) || stamp.Surface.FocusEpoch != args.FocusEpoch)
        {
            return default;
        }

        if (TextEditing is { } legacy)
        {
            legacy.OnKey(isDown, args);
            return default;
        }

        return stamp.Surface.TextSelection.KeyAsync(this, isDown, args);
    }

    private static ValueTask OfferActivation(Press activation, RoutedInputEventArgs args, PointerRouteKind? pointer, bool isDown)
    {
        if (args is KeyEventArgs key)
        {
            activation.OnKey(isDown, key);
        }
        else if (args is PointerEventArgs pointerArgs && pointer is { } kind)
        {
            activation.OnPointer(kind, pointerArgs);
        }

        return default;
    }

    private static ValueTask OfferComposedBehavior(InputBehavior behavior, RoutedInputEventArgs args, PointerRouteKind? pointer,
        bool isDown)
    {
        return args switch
        {
            KeyEventArgs key => behavior.Key(isDown, key),
            PointerEventArgs pointerArgs when pointer is { } kind => behavior.Pointer(kind, pointerArgs),
            WheelEventArgs wheel => behavior.Wheel(wheel),
            _ => default,
        };
    }

    private async ValueTask ComposedDefaultsAfterAsync(ValueTask delivery, RoutedInputEventArgs args, DeliveryStamp stamp,
        PointerRouteKind? pointer, bool isKeyDown, InputBehaviorPhase next)
    {
        await delivery;
        await DeliverComposedDefaults(args, stamp, pointer, isKeyDown, next);
    }

    private async ValueTask ActivateAfterAsync(ValueTask delivered, PointerRouteKind kind, PointerEventArgs e, DeliveryStamp stamp)
    {
        await delivered;
        await DeliverPointerDefaults(kind, e, stamp);
    }

    private async ValueTask KeyActivateAfterAsync(ValueTask delivered, bool isDown, KeyEventArgs e, DeliveryStamp stamp)
    {
        await delivered;
        await DeliverComposedDefaults(e, stamp, pointer: null, isDown, InputBehaviorPhase.Gesture);
    }

    private async ValueTask WheelDefaultsAfterAsync(ValueTask delivered, WheelEventArgs e, DeliveryStamp stamp)
    {
        await delivered;
        await DeliverComposedDefaults(e, stamp, pointer: null, isKeyDown: false, InputBehaviorPhase.Gesture);
    }

    /// <summary>Sets or clears interaction flags, repainting when the visible state or focus ring changes.</summary>
    internal void SetFlags(InteractionFlags flags, bool on)
    {
        var updated = on ? _flags | flags : _flags & ~flags;
        if (updated == _flags)
        {
            return;
        }

        var change = updated ^ _flags;
        bool onlyHoverChanged = change == InteractionFlags.Hovered;
        _flags = updated;
        if (change == InteractionFlags.Focused) { InvalidateFocusPaint(); return; }
        Invalidate(Affects.Paint, restrictHoverPaint: onlyHoverChanged && HasInvariantHoverPaint);
    }

    /// <summary>
    /// Tells a control that held pointer capture that its gesture ended, by release, loss, cancellation or transfer, so a
    /// painted part such as a scroll bar thumb stops dragging.
    /// </summary>
    internal virtual void CaptureEnded()
    {
    }

    // A live control gesture may supply a cursor over the ordinary latched capture cursor.
    internal virtual Cursor? CaptureCursor => null;

    // Settles one button before routed handlers. True means the captured cursor must be resolved again.
    internal virtual bool SettleCaptureButton(PointerButton button) => false;

    /// <summary>Ends a pointer press without activating, as when capture ends.</summary>
    internal void CancelPointerPress() => _activation?.CancelPointer();

    /// <summary>Ends an owned key press without activating, as when focus leaves the control.</summary>
    internal virtual void CancelKeyPress() => _activation?.CancelKey();

    /// <summary>Drops every input subscription and the activation's state, as disposal requires of the framework.</summary>
    private protected void ReleaseInputState()
    {
        _pointerDown = default;
        _pointerMove = default;
        _pointerUp = default;
        _pointerEnter = default;
        _pointerLeave = default;
        _wheel = default;
        _keyDown = default;
        _keyUp = default;
        ReleaseDragState();
        _activation?.Release();
        TextEditing?.Release();
    }

    /// <summary>Attaches the control's one activation.</summary>
    internal void VerifyPressAvailable()
    {
        VerifyMutable();
        if (_activation is not null || _composition?.InputAt(InputBehaviorPhase.Activation) is not null)
        {
            throw new InvalidOperationException("The control already has an activation.");
        }
    }

    internal void AttachPress(Press press)
    {
        _activation = press;
        TextEditing?.Synchronize();
        InvalidateSelectionOrder();
        NotifyDesignInputEligibilityChanged();
    }

    /// <summary>Gets the interaction flags.</summary>
    internal InteractionFlags Flags => _flags;

    // The public event starts after the override only while the delivery is live, whether the override completed at once
    // or after an await: a control removed, disposed, hidden or disabled meanwhile, or whose window closed, even if it was
    // shown again on a new surface, gets no new raise. A raise already begun completes as documented.
    private ValueTask Deliver<TArgs>(ValueTask pending, HandlerList<TArgs> handlers, TArgs e, DeliveryStamp stamp)
        where TArgs : RoutedInputEventArgs
    {
        if (!pending.IsCompletedSuccessfully)
        {
            return DeliverLaterAsync(pending, handlers, e, stamp);
        }

        _ = pending.AsTask();
        return e.Handled || !IsLive(stamp) ? default : handlers.RaiseRoutedAsync(this, e, stamp);
    }

    private async ValueTask DeliverLaterAsync<TArgs>(ValueTask pending, HandlerList<TArgs> handlers, TArgs e, DeliveryStamp stamp)
        where TArgs : RoutedInputEventArgs
    {
        await pending;
        if (!e.Handled && IsLive(stamp))
        {
            await handlers.RaiseRoutedAsync(this, e, stamp);
        }
    }
}

/// <summary>Identifies one delivery: the window it runs in and that window's route, taken before application code runs.</summary>
/// <remarks>
/// The receiving control adds its attachment before running any override, so a control detached and attached again to
/// the same window is a new receiver that a delivery begun earlier never reaches.
/// </remarks>
internal readonly record struct DeliveryStamp(SurfaceRoot Surface, int Route, int Attachment = 0);

/// <summary>The interaction flags the framework owns for every control. Values combine.</summary>
[Flags]
internal enum InteractionFlags
{
    None = 0,
    Hovered = 1,
    Pressed = 2,
    Focused = 4,
    Busy = 8,
}

/// <summary>Which pointer route is delivered.</summary>
public enum PointerRouteKind
{
    /// <summary>A pointer button press.</summary>
    Down,
    /// <summary>Pointer motion.</summary>
    Move,
    /// <summary>A pointer button release.</summary>
    Up,
    /// <summary>The pointer entered a control.</summary>
    Enter,
    /// <summary>The pointer left a control.</summary>
    Leave,
}
