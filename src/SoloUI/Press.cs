using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI;

/// <summary>
/// The activation of section 8, attached to any control, containers included: press, capture, drag out and back, release,
/// Space and Enter, cancellation, Busy and its opt-out. The control then never tracks press, capture or Busy itself.
/// </summary>
/// <remarks>
/// <para>
/// Pressing inside shows Pressed and captures the pointer to the control, even when the press landed on a child, so a
/// clickable card owns its whole gesture; dragging out shows the normal look and dragging back shows Pressed again;
/// releasing inside activates. Space shows Pressed wherever the pointer is and activates on release; Enter activates at
/// once. Releasing outside, losing capture, the window deactivating, focus leaving during a Space press, or the control
/// being disabled, hidden, detached or disposed ends the press without activating, including while an earlier handler of
/// the same input was still running. The control's own input overrides and events run first; one that sets
/// <see cref="RoutedInputEventArgs.Handled"/> on a press or release keeps the activation from it.
/// </para>
/// <para>
/// Press raises <see cref="Click"/>. While a handler is still running the control is Busy and further activations are
/// dropped, unless <see cref="BlocksWhileBusy"/> is turned off. Changes made from code always apply.
/// </para>
/// </remarks>
public sealed class Press
{
    private readonly PressTracker _press = new();
    private long _touchPress;
    private readonly UIEvent<ActivationEventArgs> _click;
    private ActivationEventArgs? _freeArgs;
    private bool _starting;

    internal void ActivateFromRoute(InvocationContext invocation) => Activate(invocation);

    internal bool TrackTouch(long contact, TouchGesturePhase phase)
    {
        if (phase == TouchGesturePhase.Started && _touchPress == 0)
        {
            _touchPress = contact;
            UpdatePressed();
            return false;
        }
        if (_touchPress != contact || phase is not (TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)) { return false; }
        _touchPress = 0;
        UpdatePressed();
        return phase == TouchGesturePhase.Completed;
    }
    private bool _pointerInside;

    /// <summary>Attaches an activation to <paramref name="owner"/> and makes it focusable.</summary>
    /// <param name="owner">The control a press activates; it can have only one activation.</param>
    /// <exception cref="InvalidOperationException">The control already has an activation.</exception>
    public Press(Control owner)
        : this(owner, onClick: null)
    {
    }

    internal Press(Control owner, UIHandler<ActivationEventArgs>? onClick)
    {
        ArgumentNullException.ThrowIfNull(owner);
        owner.VerifyPressAvailable();
        Owner = owner;
        _click = new UIEvent<ActivationEventArgs>(owner, onClick);
        owner.AttachPress(this);
    }

    /// <summary>Occurs when the user activates the control.</summary>
    /// <remarks>An async handler keeps the control Busy until it completes; the window stays responsive meanwhile.</remarks>
    public event UIHandler<ActivationEventArgs>? Click
    {
        add => _click.Add(value);
        remove => _click.Remove(value);
    }

    /// <summary>Gets the control the activation belongs to.</summary>
    public Control Owner { get; }

    /// <summary>Gets or sets whether activations are dropped while a Click handler is still running. True by default.</summary>
    /// <remarks>Turn it off for a button that becomes "Stop" while its work runs.</remarks>
    public bool BlocksWhileBusy
    {
        get => field;
        set
        {
            Owner.VerifyPartOwnerAccess();
            field = value;
        }
    } = true;

    /// <summary>Gets whether the control is pressed by the pointer or the Space key.</summary>
    public bool IsPressed => _press.IsPressed;

    /// <summary>Gets whether a Click handler is still running.</summary>
    public bool IsBusy => Owner.IsBusy;

    internal bool RepeatsEnter { get; set; } = true;
    internal Func<System.Drawing.PointF, bool>? PointerRegion { get; set; }

    /// <summary>Handles a pointer event: a press or release the owner left unhandled, and every move for feedback.</summary>
    internal void OnPointer(PointerRouteKind kind, PointerEventArgs e)
    {
        if (kind == PointerRouteKind.Move)
        {
            if (_press.IsPointerPressed)
            {
                _pointerInside = IsInside(e);
                UpdatePressed();
            }

            return;
        }

        if (e.Button != PointerButton.Left)
        {
            return;
        }

        if (kind == PointerRouteKind.Down)
        {
            // Only a live gesture arms the press, which then moves to the owner; after an await the gesture may have ended,
            // the owner been disabled, hidden or detached, and then nothing is armed.
            if (_press.IsPointerPressed || PointerRegion is not null && !IsInside(e) ||
                Owner.Surface?.Router.TryTakeCapture(Owner, e.Gesture) != true)
            {
                return;
            }

            _press.PressPointer();
            _pointerInside = true;
            UpdatePressed();
            e.Handled = true;
        }
        else if (kind == PointerRouteKind.Up && _press.IsPointerPressed)
        {
            var activates = _press.ReleasePointer(IsInside(e) && Owner.CanTakeInput);
            UpdatePressed();
            e.Handled = true;
            if (activates)
            {
                Activate(e.Invocation);
            }
        }
    }

    /// <summary>Handles a key event the owner and its handlers left unhandled.</summary>
    internal void OnKey(bool isDown, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            if (isDown && !e.IsRepeat)
            {
                // Alt+Space belongs to the window even when a button holds focus.
                if (e.Modifiers == KeyModifiers.Alt || !CanArmKey(e))
                {
                    return;
                }

                _press.PressKey();
                UpdatePressed();
                e.Handled = true;
            }
            else if (!isDown && _press.IsKeyPressed)
            {
                var activates = _press.ReleaseKey() && Owner.CanTakeInput;
                UpdatePressed();
                e.Handled = true;
                if (activates)
                {
                    Activate(e.Invocation);
                }
            }
            else if (_press.IsKeyPressed)
            {
                e.Handled = true;
            }
        }
        else if (isDown && e.Key is Key.Enter or Key.NumpadEnter && CanArmKey(e))
        {
            e.Handled = true;
            if (!e.IsRepeat || RepeatsEnter)
            {
                Activate(e.Invocation);
            }
        }
    }

    /// <summary>Ends a pointer press without activating.</summary>
    internal void CancelPointer()
    {
        _press.ReleasePointer(inside: false);
        UpdatePressed();
    }

    /// <summary>Ends a Space press without activating.</summary>
    internal void CancelKey()
    {
        _press.ReleaseKey();
        UpdatePressed();
    }

    /// <summary>Drops the Click handlers and any press, as the owner's disposal requires.</summary>
    internal void Release()
    {
        _freeArgs = null;
        _press.Cancel();
        _touchPress = 0;
        UpdatePressed();
    }

    // A key press belongs to the focused control or a control containing it, while that control can take input, and only
    // if focus has not moved since the key was routed: focus leaving and returning during an await ended that gesture.
    private bool CanArmKey(KeyEventArgs e)
    {
        if (!Owner.CanTakeInput || Owner.Surface is not { KeyboardRecipient: { } focused } surface || surface.FocusEpoch != e.FocusEpoch)
        {
            return false;
        }

        for (Control? control = focused; control is not null; control = control.Parent)
        {
            if (control == Owner)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsInside(PointerEventArgs e)
    {
        if (e.OutsideSurface || Owner.Window is null) { return false; }
        var point = e.GetPosition(Owner);
        return Owner.LocalBounds.Contains(point) && (PointerRegion?.Invoke(point) ?? true);
    }

    private void UpdatePressed() =>
        Owner.SetFlags(InteractionFlags.Pressed,
            on: (_press.IsPointerPressed && _pointerInside) || _press.IsKeyPressed || _touchPress != 0);

    /// <summary>Invokes the same activation as a click, without native input authority.</summary>
    /// <returns>True when Click completes, or false when the control declines the activation.</returns>
    public ValueTask<bool> InvokeAsync() => InvokeAsync(default);

    /// <summary>Invokes this action with the actual presenter and its captured cause.</summary>
    /// <param name="invocation">The captured input and presenter.</param>
    /// <returns>True when Click completes, or false when the control declines the activation.</returns>
    public ValueTask<bool> InvokeAsync(InvocationContext invocation) => InvokeCore(invocation, Owner.CanTakeInput);

    // A separate presenter checks the semantic owner's eligibility before starting the shared action.
    internal ValueTask<bool> InvokeFromPresenterAsync(InvocationContext invocation, ItemContextMenuTarget? item = null) =>
        InvokeCore(invocation, eligible: true, item);

    private ValueTask<bool> InvokeCore(InvocationContext invocation, bool eligible, ItemContextMenuTarget? item = null)
    {
        Owner.VerifyPartOwnerAccess();
        if (!eligible || (IsBusy || _starting) && BlocksWhileBusy)
        {
            return new ValueTask<bool>(false);
        }

        var args = _freeArgs ?? new ActivationEventArgs();
        _freeArgs = null;
        args.Invocation = invocation;
        args.ItemTarget = item;
        var started = _starting;
        _starting = true;
        var surface = Owner.Surface;
        int attachment = Owner.Attachment;
        var retained = Owner.RetainOperationRows();
        var suspended = false;
        try
        {
            var after = (Owner.Window as Dialog)?.CancelStepForActivation(Owner);
            var pending = _click.InvokeAsync(args);
            if (!pending.IsCompletedSuccessfully)
            {
                suspended = true;
                return ContinueAsync(pending, args, after, retained, surface, attachment);
            }

            _ = pending.AsTask();
            after?.Invoke();
            ReportCompleted(surface, attachment);
            return new ValueTask<bool>(true);
        }
        finally
        {
            _starting = started;
            if (!suspended)
            {
                ReleaseArgs(args);
                retained?.Release();
            }
        }
    }

    private void Activate(InvocationContext invocation)
    {
        if (Owner.Surface?.Host is { } host)
        {
            host.Application.Boundary.Run(new PostedWork(() => DeliverActivationAsync(invocation)));
        }
    }

    private ValueTask DeliverActivationAsync(InvocationContext invocation)
    {
        var pending = InvokeAsync(invocation);
        if (pending.IsCompletedSuccessfully)
        {
            pending.GetAwaiter().GetResult();
            return default;
        }

        return AwaitDeliveryAsync(pending);
    }

    private static async ValueTask AwaitDeliveryAsync(ValueTask<bool> pending) => await pending;

    private void ReportCompleted(SurfaceRoot? surface, int attachment)
    {
        if (surface is not null && Owner.Surface == surface && Owner.Attachment == attachment)
        {
            surface.ReportActionCompleted(Owner);
        }
    }

    private async ValueTask<bool> ContinueAsync(ValueTask pending, ActivationEventArgs args, Action? after,
        OperationRetention? retained, SurfaceRoot? surface, int attachment)
    {
        try
        {
            Owner.BeginBusy();
            await pending;
            after?.Invoke();
            ReportCompleted(surface, attachment);
            return true;
        }
        finally
        {
            ReleaseArgs(args);
            try { Owner.EndBusy(); }
            finally { retained?.Release(); }
        }
    }

    private void ReleaseArgs(ActivationEventArgs args)
    {
        args.Invocation = default;
        args.ItemTarget = null;
        if (!Owner.IsDisposingOrDisposed)
        {
            _freeArgs = args;
        }
    }
}
