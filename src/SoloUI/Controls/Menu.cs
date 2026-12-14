using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

// Design: Menu.
// Look: Popup look with PopupPadding top and bottom, at least 160 wide and as wide as the widest item. Items come from
//   MenuItem and Separator. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Up and Down move the highlight, skipping separators and disabled items and wrapping; Home and End jump;
//   an access letter activates its item; Right opens a submenu, Left closes it. Hovering moves the highlight; a
//   submenu opens after resting 300 ms on its item and stays while the pointer travels toward it.
//   A constrained popup scrolls its rows and reveals the item reached by the keyboard.
/// <summary>A dropdown menu of <see cref="MenuItem"/> and <see cref="Separator"/> controls shown in a popup (section 22).</summary>
/// <remarks>
/// <para>
/// A menu opened from code, a menu bar or a context menu takes the keyboard while open; its submenus open beside their items
/// and the keyboard reaches the innermost one. Up and Down move the highlight, skipping separators and disabled items and
/// wrapping; Home and End jump; an access letter activates its item; Right opens a submenu and Left closes it; Enter and
/// Space activate; Escape closes the innermost menu. When the popup cannot show every item, the wheel and scroll bar
/// move the rows, and keyboard navigation reveals the highlighted item.
/// </para>
/// <para>
/// Hovering moves the highlight. Resting 300 ms on an item opens its submenu, or closes a submenu open for another item, so
/// a pointer travelling from an item into its submenu across other items keeps it open. Releasing over an item activates
/// it. Activation starts the item's Click with the live invocation, then closes the chain.
/// </para>
/// </remarks>
public partial class Menu : Control
{
    private const float _minimumWidth = 160;
    private static readonly TimeSpan _restDelay = TimeSpan.FromMilliseconds(300);

    private readonly ControlCollection _controls;
    private Popup? _popup;
    private MenuItem? _ownerItem;
    private MenuItem? _highlighted;
    private MenuItem? _resting;
    private UITimer? _restTimer;
    private Menu? _openSubmenu;
    private MenuPress? _pointerPress;
    private bool _keyboard;
    private bool _acceptPointerEnter;

    /// <summary>Creates an empty menu.</summary>
    public Menu()
    {
        _controls = new ControlCollection(this);
        _scroll = new Scroll(null, _verticalBar, ViewportMoved);
        AddPart(_verticalBar, above: true);
        Composition.Add(_scroll, CompositionLayer.Content);
        Focusable = true;
    }

    /// <summary>Gets the ordered menu content description.</summary>
    public static new DesignTable<Menu> DesignInfo { get; } =
        DesignTable.Extend<Menu>(Control.DesignInfo, static () => new Menu())
            .Collection<Control>(nameof(Controls), static menu => menu.Controls,
                static (menu, index, item) => menu.Controls.Insert(index, item),
                static (menu, index) => menu.Controls.RemoveAt(index))
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets the items, <see cref="MenuItem"/> and <see cref="Separator"/> controls only, in order.</summary>
    /// <remarks>Assign a collection expression in an object initializer to add several at once.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }

    /// <summary>Gets whether the menu is shown.</summary>
    public bool IsOpen => _popup?.IsOpen == true;

    internal Popup? ShowingPopup => _popup;
    internal bool FollowsWindowBackdrop { get; init; }

    /// <summary>Gets the item whose submenu this menu is, or null.</summary>
    internal MenuItem? OwnerItem
    {
        get => _ownerItem;
        set
        {
            if (ReferenceEquals(_ownerItem, value)) { return; }
            _ownerItem = value;
            LogicalOwnerRevision++;
        }
    }

    internal int LogicalOwnerRevision { get; private set; }

    internal SplitButton? SplitOwner
    {
        get;
        set
        {
            if (field == value) { return; }
            field = value;
            LogicalOwnerRevision++;
        }
    }

    /// <summary>Gets the highlighted item, or null.</summary>
    internal MenuItem? Highlighted => _highlighted;

    /// <summary>Gets whether access letters are underlined: the keyboard opened the chain, or Alt is held.</summary>
    internal bool ShowsAccessKeys => Root._keyboard;

    /// <summary>Gets the first menu of the chain this menu belongs to.</summary>
    internal Menu Root => OwnerItem?.Parent is Menu parent ? parent.Root : this;

    /// <summary>Gets the innermost open menu of this menu's chain, where the keyboard acts.</summary>
    internal Menu Innermost => _openSubmenu is { IsOpen: true } submenu ? submenu.Innermost : this;

    /// <summary>Closes the menu and its open submenus.</summary>
    public void Close()
    {
        VerifyOwnerThread();
        MenuCloseRequested();
        CloseShowing();
    }

    private void CloseShowing()
    {
        StopResting();
        if (_popup is { IsOpen: true } popup)
        {
            popup.Close();
        }
    }

    private protected virtual void MenuCloseRequested()
    {
    }

    /// <summary>Pads the items by the theme's popup padding above and below.</summary>
    /// <param name="metrics">The effective theme metrics.</param>
    /// <returns>The default padding.</returns>
    protected override Thickness DefaultPadding(ThemeMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        return new Thickness(0, metrics.PopupPadding, 0, metrics.PopupPadding);
    }

    /// <summary>Moves the highlight, opens and closes submenus and activates items from the keyboard.</summary>
    /// <param name="e">The key arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Modifiers == KeyModifiers.Alt && e.Key is >= Key.A and <= Key.Z && Root.OwnerItem?.Bar is { } bar)
        {
            e.Handled = bar.OpenByAccess((char)('A' + (e.Key - Key.A)));
            return default;
        }

        if (e.Modifiers is not (KeyModifiers.None or KeyModifiers.Shift))
        {
            return default;
        }

        // The keyboard acts in the innermost open menu of the chain.
        var menu = Innermost;
        menu.Root._keyboard = true;
        e.Handled = menu.HandleKey(e.Key, e.Invocation);
        Invalidate(Affects.Paint);
        return default;
    }

    /// <summary>Keeps a menu bar's shortcut registrations in step with the items.</summary>
    /// <param name="control">The item that arrived.</param>
    protected override void OnControlAdded(Control control) => OwnerItem?.MenuStructureChanged();

    /// <summary>Keeps a menu bar's shortcut registrations in step with the items.</summary>
    /// <param name="control">The item that left.</param>
    protected override void OnControlRemoved(Control control)
    {
        if (control == _highlighted)
        {
            _highlighted = null;
            HighlightChanged?.Invoke(null);
        }

        OwnerItem?.MenuStructureChanged();
    }

    /// <summary>Called when the menu's popup closed, for whatever reason, as a context menu forgets its control.</summary>
    private protected virtual void MenuClosed()
    {
    }

    /// <summary>Refuses children other than menu items and separators.</summary>
    private protected override Exception? ChildRefusal(Control child) => child switch
    {
        _ when ReferenceEquals(child, _verticalBar) => null,
        MenuItem item when IncludesMenu(item.Submenu, this) => new InvalidOperationException("A menu cannot contain itself."),
        MenuItem or Separator => null,
        _ => new InvalidOperationException("A menu holds only MenuItem and Separator controls."),
    };

    private static bool IncludesMenu(Menu? current, Menu sought)
    {
        if (current == sought)
        {
            return true;
        }

        if (current is not null)
        {
            foreach (var child in current.Controls)
            {
                if (child is MenuItem item && IncludesMenu(item.Submenu, sought))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Stops the rest timer and closes the menu, as the menu's disposal requires.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        CleanupFailures failures = default;
        failures.Capture(this, static menu => menu.StopResting());
        _restTimer = null;
        if (_highlighted is not null)
        {
            _highlighted = null;
            failures.Capture(this, static menu => menu.HighlightChanged?.Invoke(null));
        }
        if (OwnerItem is { } owner && owner.Submenu == this)
        {
            failures.Capture((Owner: owner, Menu: this), static state => state.Owner.ReleaseSubmenu(state.Menu));
        }
        if (SplitOwner is { } split)
        {
            failures.Capture((Owner: split, Menu: this), static state => state.Owner.ReleaseMenu(state.Menu));
        }

        var popup = _popup;
        _popup = null;
        if (popup is { IsDisposingOrDisposed: false })
        {
            failures.Capture(popup, static showing => showing.Dispose());
        }

        failures.Add(base.ReleaseFrameworkState());
        return failures;
    }

    /// <summary>
    /// Opens the menu in a popup anchored to <paramref name="anchor"/> within <paramref name="parent"/>, joining the window
    /// the parent is shown in; a submenu, or a menu opened by the keyboard, highlights its first item.
    /// </summary>
    internal Result<PlatformException> OpenAt(
        Control parent, RectangleF anchor, PopupSide side, bool keyboard, InvocationContext? invocation = null,
        ItemContextMenuTarget? itemTarget = null, bool preserveParentFocus = false, Action<Popup>? shown = null,
        PopupOpener opener = default, bool grabInput = true)
    {
        VerifyMutable();
        if (parent.Window is not { } window)
        {
            throw new InvalidOperationException("The menu opens from a control in a shown window.");
        }
        if (SplitOwner is { } owner && parent != owner)
        {
            return new(new PlatformException("The menu is owned by a different anchor."));
        }

        CloseShowing();
        if (_popup is not null || Parent is not null || IsDisposingOrDisposed)
        {
            return new(new PlatformException("Another menu showing owns the content."));
        }

        var backdrop = Root.FollowsWindowBackdrop ? window.EffectiveBackdrop : WindowBackdrop.Opaque;
        var popup = CreatePopup(itemTarget, preserveParentFocus, backdrop, grabInput);
        if (!grabInput) { popup.DismissOutsideAnchor = parent; }
        popup.TracksOpeningPress = parent is MenuItem { Parent: MenuBar } && invocation?.Kind == InvocationKind.PointerGesture;
        _popup = popup;
        _keyboard = keyboard;
        _acceptPointerEnter = !keyboard;
        _highlighted = null;
        bool opened = false;
        try
        {
            popup.BorrowContent(this);
            window.Popups.Add(popup);
            var result = popup.OpenFrom(opener, parent, anchor, side, PopupAlignment.Start, invocation);
            opened = result.IsSuccess && _popup == popup && popup.IsOpen;
            if (opened && keyboard)
            {
                MoveHighlight(1, from: -1);
            }
            if (opened && _popup == popup && popup.IsOpen) { shown?.Invoke(popup); }

            return result;
        }
        finally
        {
            if (!opened && _popup == popup)
            {
                _popup = null;
                popup.Dispose();
            }
        }
    }

    internal void ItemEntered(MenuItem item)
    {
        if (_acceptPointerEnter && IsOpen && item.CanTakeInput && item.Submenu is { IsOpen: false })
        {
            Highlight(item);
            Rest(item);
        }
    }

    internal void ItemLeft(MenuItem item)
    {
        if (_resting == item) { StopResting(); }
    }

    /// <summary>Handles the pointer for one of the menu's items: hover highlights, rest opens submenus, release activates.</summary>
    internal void ItemPointer(MenuItem item, PointerRouteKind kind, PointerEventArgs e)
    {
        switch (kind)
        {
            case PointerRouteKind.Move:
                // A real move can take over after a keyboard-open popup appears under a stationary pointer.
                _acceptPointerEnter = true;
                if (_highlighted != item)
                {
                    Highlight(item.CanTakeInput ? item : null);

                    // Resting decides: the item's submenu opens, or another open submenu closes, after the delay.
                    Rest(item);
                }

                break;
            case PointerRouteKind.Down when e.Button == PointerButton.Left && item.Submenu is not null && item.CanTakeInput:
                StopResting();
                if (new PopupOpener(item).TryToggle(e.Invocation)) { _pointerPress = null; break; }
                RememberPointerPress(item, e);
                OpenSubmenu(item, keyboard: false, e.Invocation);
                break;
            case PointerRouteKind.Down when e.Button == PointerButton.Left:
                RememberPointerPress(item, e);
                break;
            case PointerRouteKind.Up when e.Button == PointerButton.Left:
                CompletePointerPress(e);
                break;
            default:
                break;
        }
    }

    private void RememberPointerPress(MenuItem item, PointerEventArgs args)
    {
        _pointerPress = item.CanTakeInput && Surface is { Host: { } host } surface && surface.Router.HasPointerGesture(args)
            ? new MenuPress(host, args.Gesture)
            : null;
    }

    private void CompletePointerPress(PointerEventArgs args)
    {
        var press = _pointerPress;
        _pointerPress = null;
        if (Surface is not { Host: { } host } surface ||
            surface.Router.RoutedPointerHit(args) is not MenuItem target || target.Parent != this)
        {
            return;
        }

        if (press is { } local && local.Host == host && local.Gesture == args.Gesture && surface.Router.HasPointerGesture(args))
        {
            Activate(target, keyboard: false, args.Invocation);
        }
        else
        {
            Root.OwnerItem?.Bar?.ReleaseTitlePressInPopup(this, target, args);
        }
    }

    private readonly record struct MenuPress(WindowHost Host, int Gesture);

    /// <summary>Opens a submenu or starts the item command under the current invocation.</summary>
    internal void Activate(MenuItem item, bool keyboard, InvocationContext invocation)
    {
        if (!item.CanTakeInput)
        {
            return;
        }

        if (item.Submenu is not null)
        {
            if (invocation.Kind != InvocationKind.Touch || !new PopupOpener(item).TryToggle(invocation))
            {
                OpenSubmenu(item, keyboard, invocation);
            }
            return;
        }

        if (Surface?.Host is { } host)
        {
            var showing = Root._popup;
            var target = (showing as MenuPopup)?.ItemTarget;
            if (target is not null && !target.TryResolve(out _))
            {
                CloseChain();
                return;
            }
            host.Application.Boundary.Observe(item.InvokeCommandAsync(invocation, showing, target));
        }
    }

    /// <summary>Closes the chain this menu belongs to, from its root, and the menu bar's open state with it.</summary>
    internal void CloseChain() => Root.Close();

    // The popup carrying this menu; its closing, by code, Escape, an outside press or the owner, resets the menu's state.
    private MenuPopup CreatePopup(ItemContextMenuTarget? itemTarget, bool preserveParentFocus, WindowBackdrop backdrop, bool grabInput)
    {
        var popup = new MenuPopup(this, itemTarget, backdrop)
        {
            GrabsInput = grabInput && OwnerItem?.Parent is not Menu,
            Adjustments = Popup.DefaultAdjustments | PopupAdjustments.Resize,
            PreserveParentFocus = preserveParentFocus,
        };
        if (Root.FollowsWindowBackdrop) { popup.UseCaptionFace(); }
        popup.Closed += (_, e) =>
        {
            CleanupFailures failures = default;
            var current = popup.Content;
            if (current._popup == popup)
            {
                current._popup = null;
                failures.Capture((Menu: current, e.Reason), static state => state.Menu.Closed(state.Reason));
            }

            failures.Capture(popup, static showing => showing.Dispose());
            failures.ThrowIfAny();
            return default;
        };
        return popup;
    }

    internal Result<PlatformException> SwitchPresentation(Menu next, MenuItem anchor, bool keyboard, Action commitTitle)
    {
        if (_popup is not MenuPopup { IsOpen: true } popup || next._popup is not null || next.IsDisposingOrDisposed)
        {
            return new(new PlatformException("The next menu cannot use the active presentation."));
        }

        return popup.ReplaceBorrowedMenu(this, next, anchor, () =>
        {
            _popup = null;
            next._popup = popup;
            popup.Content = next;
            commitTitle();
            StopResting();
            _pointerPress = null;
            _openSubmenu = null;
            Highlight(null);
            ResetViewport();
            next._keyboard = keyboard;
            next._acceptPointerEnter = !keyboard;
            if (keyboard)
            {
                next.MoveHighlight(1, from: -1);
            }

        });
    }

    private sealed class MenuPopup(Menu content, ItemContextMenuTarget? itemTarget, WindowBackdrop backdrop) : Popup
    {
        internal Menu Content { get; set; } = content;
        internal ItemContextMenuTarget? ItemTarget { get; } = itemTarget;
        internal override float PresentationCornerRadius => EffectiveTheme.Metrics.CornerRadius;
        internal override WindowBackdrop PresentationBackdrop => backdrop;

        internal void UseCaptionFace()
        {
            Composition.Add(new Visuals.Box { CornerRadius = 0, ThemeFill = _ => backdrop.WithOpacity(BackColor) },
                CompositionLayer.Background);
            Composition.Add(new Visuals.Box { Border = true, ThemeFill = static _ => Color.Empty },
                CompositionLayer.Overlay);
        }
    }

    private void Closed(PopupCloseReason reason)
    {
        MenuClosed();
        _pointerPress = null;
        StopResting();
        _openSubmenu = null;
        Highlight(null);
        ResetViewport();
        if (OwnerItem?.Parent is Menu parent && parent._openSubmenu == this)
        {
            parent._openSubmenu = null;
        }
        else if (OwnerItem?.Parent is MenuBar bar)
        {
            bar.MenuClosed(this, reason);
        }
    }

    internal void HighlightHostedChoice(MenuItem? item)
    {
        if (item is not null) { Highlight(item, reveal: true); }
    }

    internal void HandleHostedChoiceKey(KeyEventArgs key)
    {
        if (!IsOpen) { return; }
        if (key.Key is Key.Escape or Key.Tab) { Close(); }
        else if (key.Modifiers == KeyModifiers.None) { _ = HandleKey(key.Key, key.Invocation); }
    }

    // One key in this menu; whether it was used.
    private bool HandleKey(Key key, InvocationContext invocation)
    {
        if (!SettleViewportInput()) { return false; }
        var current = _highlighted is null ? -1 : _controls.IndexOf(_highlighted);
        switch (key)
        {
            case Key.Down:
                MoveHighlight(1, ArrowStart(1, current));
                return true;
            case Key.Up:
                MoveHighlight(-1, ArrowStart(-1, current));
                return true;
            case Key.Home:
                MoveHighlight(1, -1);
                return true;
            case Key.End:
                MoveHighlight(-1, _controls.Count);
                return true;
            case Key.Right when _highlighted is { Submenu: not null } parentItem:
                OpenSubmenu(parentItem, keyboard: true);
                return true;
            case Key.Right when OwnerItem?.Parent is not Menu:
                return Root.OwnerItem?.Bar is { } bar && bar.MoveFromMenu(1);
            case Key.Left when OwnerItem?.Parent is Menu parent:
                Close();
                if (parent._openSubmenu == this)
                {
                    parent._openSubmenu = null;
                }
                return true;
            case Key.Escape when OwnerItem?.Parent is Menu:
                _popup?.CloseFor(PopupCloseReason.Escape);
                return true;
            case Key.Left:
                return Root.OwnerItem?.Bar is { } leftBar && leftBar.MoveFromMenu(-1);
            case Key.Enter or Key.NumpadEnter or Key.Space when _highlighted is { } chosen:
                Activate(chosen, keyboard: true, invocation);
                return true;
            case >= Key.A and <= Key.Z or >= Key.Digit0 and <= Key.Digit9:
                return ActivateByAccess(key, invocation);
            default:
                return false;
        }
    }

    // The first enabled item whose access letter is the key's activates; several share it: the highlight moves to the next.
    private bool ActivateByAccess(Key key, InvocationContext invocation)
    {
        var letter = key <= Key.Z ? (char)('A' + (key - Key.A)) : (char)('0' + (key - Key.Digit0));
        MenuItem? first = null;
        var matches = 0;
        foreach (var child in _controls)
        {
            if (child is MenuItem { AccessKey: { } access } item && access == letter && item.CanTakeInput)
            {
                first ??= item;
                matches++;
            }
        }

        if (first is null)
        {
            return false;
        }

        if (matches == 1)
        {
            Activate(first, keyboard: true, invocation);
            return true;
        }

        // Edge case: several items share the letter; each press moves to the next one.
        var start = _highlighted is null ? -1 : _controls.IndexOf(_highlighted);
        for (var step = 1; step <= _controls.Count; step++)
        {
            if (_controls[(start + step) % _controls.Count] is MenuItem { AccessKey: { } access } next && access == letter
                && next.CanTakeInput)
            {
                Highlight(next, reveal: true);
                break;
            }
        }

        return true;
    }

    // Moves the highlight from position from by step, skipping separators and disabled items and wrapping.
    private void MoveHighlight(int step, int from)
    {
        var count = _controls.Count;
        for (var moved = 1; moved <= count; moved++)
        {
            var at = (((from + (step * moved)) % count) + count) % count;
            if (_controls[at] is MenuItem { Visible: true } item && item.CanTakeInput)
            {
                Highlight(item, reveal: true);
                return;
            }
        }
    }

    // Opens the item's submenu beside it, closing another open one first.
    internal void OpenDesignSubmenu(MenuItem item, InvocationContext invocation, Action<Popup> shown)
    {
        if (_openSubmenu is not { IsOpen: true }) { OpenSubmenu(item, keyboard: false, invocation, shown); }
    }

    private void OpenSubmenu(MenuItem item, bool keyboard, InvocationContext? invocation = null, Action<Popup>? shown = null)
    {
        if (item.Submenu is not { } submenu)
        {
            return;
        }

        if (_openSubmenu is { } other && other != submenu)
        {
            other.Close();
        }

        bool settleAnchor = keyboard && NeedsRowReveal(item);
        Highlight(item, reveal: keyboard);
        if (settleAnchor && Surface is { Host: { } anchorHost } surface)
        {
            anchorHost.Frame.SettleCurrentLayout(surface);
            if (!IsOpen || item.Parent != this) { return; }
        }
        _openSubmenu = submenu;
        if (!submenu.IsOpen)
        {
            var opened = submenu.OpenAt(item, item.LocalBounds, PopupSide.Right, keyboard, invocation,
                preserveParentFocus: shown is not null, shown: shown, opener: new(item));
            if (!opened.IsSuccess)
            {
                _openSubmenu = null;
                if (invocation?.Kind != InvocationKind.Accessibility && Surface?.Host is { } host)
                {
                    host.Application.Boundary.Observe(host.Application.ReportBuiltInFailureAsync(item, opened.Error));
                }
            }
        }
    }

    // Resting on an item: after the delay its submenu opens, or a submenu open for another item closes.
    private void Rest(MenuItem item)
    {
        var wanted = item.Submenu is not null && item.CanTakeInput;
        if (!wanted && (_openSubmenu is not { IsOpen: true }))
        {
            StopResting();
            return;
        }

        _resting = item;
        var timer = _restTimer ??= CreateRestTimer();
        timer.Stop();
        timer.Start();
    }

    private UITimer CreateRestTimer()
    {
        var timer = new UITimer(this) { Interval = _restDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            RestElapsed();
            return default;
        };
        return timer;
    }

    private void RestElapsed()
    {
        var item = _resting;
        _resting = null;
        if (item is null || !IsOpen || item.Parent != this || _highlighted != item || !item.IsPointerOver)
        {
            return;
        }

        if (item.Submenu is not null && item.CanTakeInput)
        {
            OpenSubmenu(item, keyboard: false);
        }
        else if (_openSubmenu is { } open)
        {
            open.Close();
            _openSubmenu = null;
        }
    }

    private void StopResting()
    {
        _resting = null;
        _restTimer?.Stop();
    }
}
