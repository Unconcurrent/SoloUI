using System.Drawing;

namespace SoloUI;

/// <summary>
/// The framework side of one surface, a window or a popup: its root control, input routing, focus, damage and frame
/// requests, and the host connecting it to its native surface. Every control on the surface reaches these through it;
/// the owner window keeps what belongs to windows alone, such as the title, the theme and the shortcut table.
/// </summary>
internal sealed partial class SurfaceRoot
{
    private readonly DamageRegion _damage = new(64);
    private readonly List<Control> _paintRequests = [];
    private readonly List<Control> _hoverPaintRequests = [];
    private int _frameRequests;
    private Control? _focused;

    /// <summary>Creates the surface state of <paramref name="root"/>, whose controls use <paramref name="owner"/>'s theme.</summary>
    public SurfaceRoot(Control root, Window owner, Text.SurfaceTextSelection textSelection)
    {
        Root = root;
        Owner = owner;
        TextSelection = textSelection;
    }

    /// <summary>Gets the surface's root control: the window, or the popup.</summary>
    public Control Root { get; }

    /// <summary>Gets the window whose theme and application the surface uses; the window itself for a window.</summary>
    public Window Owner { get; }

    /// <summary>Gets the theme the surface's controls use, its owner window's.</summary>
    public Theme EffectiveTheme => Owner.EffectiveTheme;

    /// <summary>Gets the window shortcut table when the surface is a window; popups have none.</summary>
    public ShortcutTable? Shortcuts => Root == Owner ? Owner.Shortcuts : null;

    /// <summary>Gets the control with keyboard focus on this surface, or null.</summary>
    public Control? FocusedControl => _focused;

    /// <summary>Gets or sets a control to focus when the surface next becomes active, as a closed popup's opener.</summary>
    public Control? PendingFocus { get; set; }

    /// <summary>Gets or sets the host connecting the surface to its native surface while it is shown.</summary>
    public WindowHost? Host { get; set; }

    /// <summary>Gets the surface's scale, physical pixels per logical unit; 1 until the system configures it.</summary>
    internal float Scale => Host is { } host ? (host.IsConfigured ? host.Configuration.Scale : host.ProvisionalScale) : 1f;

    /// <summary>Gets the damage collected for the surface's next frame, in physical pixels.</summary>
    internal DamageRegion Damage => _damage;

    /// <summary>Gets the controls whose painted area changed since the last frame.</summary>
    internal List<Control> PaintRequests => _paintRequests;

    internal List<Control> HoverPaintRequests => _hoverPaintRequests;

    internal event Action<Control>? ValueChanged;
    internal event Action<Control>? ActionCompleted;

    internal void ReportValueChange(Control control) => ValueChanged?.Invoke(control);
    internal void ReportActionCompleted(Control control) => ActionCompleted?.Invoke(control);

    /// <summary>
    /// Gets the surface's text renderer, for measuring and drawing text, or null before the surface is shown.
    /// </summary>
    internal Text.TextRenderer? TextRenderer => Host?.Frame.TextRenderer;

    internal bool AcceptsInput => Host?.Offscreen is null && Root is not Popup { AcceptsInput: false };

    /// <summary>Gets the system drag threshold in logical units, the platform's or 4 without one.</summary>
    internal float DragThreshold => Host?.Application.PlatformIfAny?.DragThreshold ?? 4;

    /// <summary>Gets the surface's input router.</summary>
    internal InputRouter Router => field ??= new InputRouter(this);

    /// <summary>Moves keyboard focus to <paramref name="control"/>, or clears it; a control that cannot hold focus clears it.</summary>
    /// <returns><see langword="true"/> when focus is on the control.</returns>
    internal bool SetFocus(Control? control)
    {
        ChangeFocusCapturing(control).ThrowIfAny();
        return control is not null && _focused == control;
    }

    // An explicit choice of the already focused control still takes precedence over a pending focus restoration.
    internal int FocusRequestEpoch { get; private set; }

    internal bool RequestFocus(Control control)
    {
        FocusRequestEpoch++;
        return SetFocus(control);
    }

    internal CleanupFailures ChangeFocusCapturing(Control? control)
    {
        var next = control is { CanHoldFocus: true } ? control : null;
        var former = _focused;
        var failures = default(CleanupFailures);
        if (next == former)
        {
            return failures;
        }

        var epoch = ++FocusEpoch;
        ContentFocusEpoch++;
        former?.SetFlags(InteractionFlags.Focused, on: false);
        _focused = next;
        next?.SetFlags(InteractionFlags.Focused, on: true);
        InvalidateFocusPainters();
        InvalidateKeyboardFocusAncestors(former);
        InvalidateKeyboardFocusAncestors(next);
        if (former is not null && Host is { IsRetiring: false })
        {
            TextSelection.StageClear();
        }

        failures.Add(CancelKeyPressesLeaving(former, next));
        failures.Capture(former, static current => current?.TextEditing?.FocusChanged(focused: false));
        if (FocusEpoch == epoch)
        {
            failures.Capture(next, static current => current?.TextEditing?.FocusChanged(focused: true));
        }

        if (FocusEpoch == epoch)
        {
            failures.Capture(next, static current => current?.FocusEntered());
        }

        // A callback that installs newer focus owns its subsequent notifications and input context.
        for (var leaving = former; FocusEpoch == epoch && leaving is not null && !Contains(leaving, next);)
        {
            var parent = leaving.Parent;
            failures.Capture(leaving.RowOperationPin, static pin => pin?.FocusReleased());
            failures.Capture(leaving, static current => current.FocusLeft());
            leaving = parent;
        }

        failures.Add(UpdateTextInputRecipientCapturing());
        if (Host is { IsRetiring: false })
        {
            failures.Capture(this, static current => Control.PublishSelectionWhenReady(current));
        }

        return failures;
    }

    private static bool Contains(Control ancestor, Control? control)
    {
        for (var current = control; current is not null; current = current.Parent)
        {
            if (current == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets a count of focus changes and ended key gestures, which suspended key deliveries compare against.</summary>
    internal int FocusEpoch { get; private set; }

    internal int ContentFocusEpoch { get; private set; }

    /// <summary>Ends every key gesture, as deactivation and surface closure do: Space presses end without activating.</summary>
    internal CleanupFailures EndKeyGestures()
    {
        var failures = default(CleanupFailures);
        failures.Capture(this, static current => current.EndKeyboardNavigation());
        FocusEpoch++;
        failures.Add(CancelKeyPressesLeaving(_focused, keep: null));
        return failures;
    }

    /// <summary>
    /// Ends key presses on <paramref name="from"/>'s ancestor chain that does not contain
    /// <paramref name="keep"/>, the control focus moves to.
    /// </summary>
    internal static CleanupFailures CancelKeyPressesLeaving(Control? from, Control? keep)
    {
        var failures = default(CleanupFailures);
        for (var control = from; control is not null;)
        {
            var parent = control.Parent;
            if (keep is null || !IsInsideOf(keep, control))
            {
                failures.Capture(control, static owner => owner.CancelKeyPress());
            }
            control = parent;
        }
        return failures;
    }

    /// <summary>Moves focus to the next or previous control that can hold it, in tree order, wrapping around.</summary>
    internal void MoveFocus(bool forward)
    {
        var start = _focused is null ? null : forward ? TreeOrder.Next(_focused, Root) : TreeOrder.Previous(_focused, Root);
        if (TreeOrder.FindFocusable(Root, start, forward) is { } next)
        {
            var previous = WebViewFocusDirection;
            WebViewFocusDirection = forward ? Platform.WebViewFocusDirection.Forward : Platform.WebViewFocusDirection.Backward;
            try { SetFocus(next); }
            finally { WebViewFocusDirection = previous; }
        }
    }

    /// <summary>
    /// Forgets a subtree detached from <paramref name="formerParent"/> at <paramref name="index"/>: capture, hover and, when
    /// focus was inside it, moves focus to the next eligible control from where the subtree was.
    /// </summary>
    internal CleanupFailures Forget(Control root, Control formerParent, int index)
    {
        // The router's cleanup failures come back to the detach, which finishes before reporting them.
        var failures = Router.Forget(root);
        if (_keyboardNavigator is { } navigator && IsInsideOf(navigator, root))
        {
            failures.Capture((this, navigator), static state => state.Item1.EndKeyboardNavigation(state.navigator));
        }

        ForgetScrollMoves(root);
        if (_focused is not { } focused || !IsInsideOf(focused, root))
        {
            return failures;
        }

        // Section 9: focus continues in Tab order from the removed subtree's former position.
        var start = TreeOrder.NextAfterRemoved(formerParent, root.TabIndex, index, Root);
        var next = TreeOrder.FindFocusable(Root, start, forward: true);
        // The removed subtree is already cut off, so the activations above it are reached from its former parent.
        failures.Add(CancelKeyPressesLeaving(formerParent, next));
        failures.Add(ChangeFocusCapturing(next));
        return failures;
    }

    /// <summary>Releases capture and moves focus away from controls that can no longer take input or hold focus.</summary>
    internal void RevalidateFocus()
    {
        var failures = Router.RevalidateCapture();
        failures.Capture(Router, static router => router.RevalidateDragAcceptance());
        if (_keyboardNavigator is { CanTakeInput: false } navigator)
        {
            failures.Capture((this, navigator), static state => state.Item1.EndKeyboardNavigation(state.navigator));
        }
        if (_focused is { CanHoldFocus: false } focused)
        {
            // Section 9: focus moves to the next eligible control after the former one, which may be inside it.
            failures.Add(ChangeFocusCapturing(TreeOrder.FindFocusable(Root, TreeOrder.Next(focused, Root), forward: true)));
        }

        failures.ThrowIfAny();
    }

    /// <summary>Gets whether the surface has style, layout or damage waiting for a frame.</summary>
    internal bool NeedsFrame => _frameRequests > 0 || Root.IsLayoutDirty || _paintRequests.Count > 0
        || _hoverPaintRequests.Count > 0 || !_damage.IsEmpty;

    /// <summary>Adds <paramref name="area"/>, in the surface's physical pixels, to the damage of the next frame.</summary>
    internal void AddDamage(Rectangle area) => _damage.Add(area);

    /// <summary>Records that <paramref name="control"/> must repaint its current area in the next frame.</summary>
    internal void RequestPaint(Control control, bool restrictHoverPaint) =>
        (restrictHoverPaint ? _hoverPaintRequests : _paintRequests).Add(control);

    /// <summary>Stops every timer owned by a control on this surface.</summary>
    internal void StopTimersInTree() => StopTimersInSubtree(Root);

    /// <summary>Gets how many changes asked for a frame since the surface last ran one, for the frame loop and tests.</summary>
    internal int FrameRequests => _frameRequests;

    private static bool IsInsideOf(Control control, Control root)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (current == root)
            {
                return true;
            }
        }

        return false;
    }

    private static void StopTimersInSubtree(Control control)
    {
        control.StopTimers();
        foreach (var child in control.Children)
        {
            StopTimersInSubtree(child);
        }
    }

    /// <summary>Records that a change needs a frame.</summary>
    internal void RequestFrame()
    {
        if (_frameRequests++ == 0 && Host is { IsRetiring: false } host)
        {
            host.Application.WakeForHostedFrame();
        }
    }

    /// <summary>Records that the surface ran a frame.</summary>
    internal void FrameCompleted() => _frameRequests = 0;
}
