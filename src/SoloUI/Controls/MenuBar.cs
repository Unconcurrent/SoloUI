using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Visuals;

namespace SoloUI.Controls;

// Design: MenuBar.
// Look: MenuBarHeight high, Card fill, 1 px Border line at the bottom, SpacingUnit start padding. Items are text 13
//   Foreground with FieldPadding and full bar height. Hovered and open items fill with the Card hover mix; Primary is
//   only for items inside a dropdown. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are
//   theme roles.
// Behaviour: Alt or F10 shows the access underlines and highlights the first item without opening it; Alt with an
//   access letter opens that menu. Left and Right move between items, wrapping, and while a menu is open switch to the
//   neighbour's menu. Down or Enter opens. While one menu is open, hovering another item switches to its menu. Escape
//   closes the menu, then leaves the bar and restores focus.
/// <summary>The top menu row of a window, of <see cref="MenuItem"/> titles opening their submenus (section 22).</summary>
/// <remarks>
/// <para>
/// Pressing a title opens its menu, and pressing it again closes it; while a menu is open, hovering another title switches
/// to its menu. Alt, or F10, highlights the first title and underlines the access letters without opening anything, and
/// Alt with a title's access letter opens that menu. With the bar highlighted, Left and Right move between titles and, while
/// a menu is open, switch menus; Down, Enter or Space open; Escape closes an open menu, and then leaves the bar, returning
/// focus where it was.
/// </para>
/// <para>
/// While the bar is in a window, every item of its menus that has a <see cref="MenuItem.Shortcut"/> and no submenu registers
/// it in the window's shortcut table, so the key runs the item's Click as activating the item would; adding an item, a
/// submenu or a shortcut updates the registrations, and leaving the window removes them.
/// </para>
/// </remarks>
public class MenuBar : Control
{
    private readonly ControlCollection _controls;
    private readonly Box _face = new() { CornerRadius = 0, ThemeFill = static theme => theme.Card };
    private readonly Box _bottom = new()
    {
        CornerRadius = 0,
        ThemeFill = static theme => theme.Border,
        UseBottomBorderHeight = true,
    };
    private readonly Dictionary<MenuItem, (Shortcut Key, Action Remove)> _registered = [];
    private MenuItem? _open;
    private MenuItem? _keyboardItem;
    private bool _keyboard;
    private TitlePress? _titlePress;

    /// <summary>Creates an empty bar; it docks at the top of its window by default.</summary>
    public MenuBar()
    {
        _controls = new ControlCollection(this);
        Dock = Edges.Top;
        Focusable = true;
        TabStop = false;
        Composition.Add(_face, CompositionLayer.Background);
        Composition.Add(_bottom, CompositionLayer.Background);
    }

    /// <summary>Gets the ordered menu title declarations.</summary>
    public static new DesignTable<MenuBar> DesignInfo { get; } =
        DesignTable.Extend<MenuBar>(Control.DesignInfo, static () => new MenuBar())
            .Collection<Control>(nameof(Controls), static bar => bar.Controls,
                static (bar, index, item) => bar.Controls.Insert(index, item),
                static (bar, index) => bar.Controls.RemoveAt(index))
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets the titles, <see cref="MenuItem"/> controls with submenus, in order.</summary>
    /// <remarks>Assign a collection expression in an object initializer to add several at once.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }

    /// <summary>Gets whether access letters are underlined: the keyboard is in the bar or opened its menu.</summary>
    internal bool ShowsAccessKeys => _keyboard;

    internal bool IsNative { get; set; }

    internal bool CanProjectTitleAppend
    {
        get
        {
            if (GetType() != typeof(MenuBar) || _open?.Submenu?.IsOpen == true || _keyboard ||
                CompositionIfAny is not { Parts: [var face, var bottom] } ||
                face.Part != _face || face.Layer != CompositionLayer.Background ||
                bottom.Part != _bottom || bottom.Layer != CompositionLayer.Background)
            {
                return false;
            }

            foreach (var child in Children)
            {
                if (child is not MenuItem item || item.GetType() != typeof(MenuItem) || !item.HasStockTitleComposition ||
                    item.IsMeasureDirty || item.IsLayoutDirty || !item.Children.IsEmpty)
                {
                    return false;
                }
            }
            return true;
        }
    }

    internal override bool KeepsContentFocusOnPress => true;

    /// <summary>Gets the title the keyboard highlights without an open menu, or null.</summary>
    internal MenuItem? KeyboardItem => _keyboard ? _keyboardItem : null;

    /// <summary>Gets whether <paramref name="item"/>'s menu is the one open.</summary>
    internal bool IsShowing(MenuItem item) => _open == item && item.Submenu is { IsOpen: true };

    /// <summary>Pads the titles by the spacing unit at the start.</summary>
    /// <param name="metrics">The effective theme metrics.</param>
    /// <returns>The default padding.</returns>
    protected override Thickness DefaultPadding(ThemeMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        return new Thickness(metrics.SpacingUnit, 0, 0, 0);
    }

    /// <summary>Measures the titles in a row, the bar's height high.</summary>
    /// <param name="available">The room offered.</param>
    /// <returns>The desired size.</returns>
    protected override SizeF MeasureCore(SizeF available) => MeasureTitles(measure: true);

    internal SizeF MeasureTitles(bool measure, float appendWidth = 0)
    {
        var height = EffectiveTheme.Metrics.MenuBarHeight;
        var width = Padding.Horizontal;
        foreach (var child in Children)
        {
            if (measure) { child.Measure(child.Visible ? new SizeF(float.PositiveInfinity, height) : SizeF.Empty); }
            if (child.Visible) { width += child.DesiredSize.Width; }
        }

        return IsNative ? SizeF.Empty : new SizeF(width + appendWidth, height);
    }

    /// <summary>Places the titles in a row at full height.</summary>
    /// <param name="size">The bar's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        _ = ArrangeTitles(size.Height, static (child, slot) => child.ArrangeExact(slot));
    }

    internal float ArrangeTitles(float height, Action<Control, RectangleF>? arrange = null)
    {
        var x = Padding.Left;
        foreach (var child in Children)
        {
            float width = child.Visible ? child.DesiredSize.Width : 0;
            arrange?.Invoke(child, new RectangleF(x, 0, width, height));
            x += width;
        }
        return x;
    }

    internal Rectangle ReadToolboxTitleBounds(MenuItem specimen)
    {
        if (!CanProjectTitleAppend || Surface?.TextRenderer is not { } renderer) { return Rectangle.Empty; }
        var size = LocalBounds.Size;
        float x = ArrangeTitles(size.Height);
        float width = specimen.MeasureToolboxTitle(this, renderer);
        return x + width <= size.Width ? ProjectChildDeviceBounds(new(x, 0, width, size.Height)) : Rectangle.Empty;
    }

    internal void PaintBarBackground(in PaintContext context, RectangleF bounds)
    {
        _face.PaintIn(context, bounds);
        _bottom.PaintIn(context, bounds);
    }

    /// <summary>Moves between titles, opens their menus, and leaves the bar, while the keyboard is in it.</summary>
    /// <param name="e">The key arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!_keyboard || e.Modifiers != KeyModifiers.None)
        {
            return default;
        }

        e.Handled = true;
        switch (e.Key)
        {
            case Key.Left:
                MoveKeyboard(-1);
                break;
            case Key.Right:
                MoveKeyboard(1);
                break;
            case Key.Down or Key.Enter or Key.NumpadEnter or Key.Space when _keyboardItem is { } item:
                OpenMenu(item, keyboard: true);
                break;
            case Key.Escape:
                Leave();
                break;
            case >= Key.A and <= Key.Z:
                e.Handled = OpenByAccess((char)('A' + (e.Key - Key.A)));
                break;
            default:
                e.Handled = false;
                break;
        }

        return default;
    }

    /// <summary>Registers the menus' shortcuts and becomes the window's menu bar.</summary>
    /// <param name="window">The window.</param>
    protected override void OnAttached(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        base.OnAttached(window);
        window.MenuBar ??= this;
        ItemsChanged();
    }

    /// <summary>Removes the shortcuts, closes an open menu and leaves the keyboard mode.</summary>
    /// <param name="window">The window.</param>
    protected override void OnDetached(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        Unregister();
        if (window.MenuBar == this)
        {
            window.MenuBar = null;
        }

        _open?.Submenu?.Close();
        _open = null;
        _keyboard = false;
        base.OnDetached(window);
    }

    /// <summary>Refuses children other than menu items.</summary>
    private protected override Exception? ChildRefusal(Control child) =>
        child is MenuItem ? null : new InvalidOperationException("A menu bar holds only MenuItem controls.");

    /// <summary>Keeps registrations in step with the titles.</summary>
    /// <param name="control">The title that arrived.</param>
    protected override void OnControlAdded(Control control) => ItemsChanged();

    /// <summary>Keeps registrations in step with the titles.</summary>
    /// <param name="control">The title that left.</param>
    protected override void OnControlRemoved(Control control)
    {
        if (_open == control && control.Parent != this)
        {
            _open = null;
            _titlePress = null;
            Leave();
        }
        ItemsChanged();
    }

    /// <summary>Registers again every shortcut under the bar, after items, submenus or shortcuts changed.</summary>
    internal void ItemsChanged()
    {
        if (Window is not { } window)
        {
            return;
        }

        var wanted = new Dictionary<MenuItem, Shortcut>();
        foreach (var child in _controls)
        {
            if (child is MenuItem { Submenu: { } menu })
            {
                CollectShortcuts(wanted, menu);
            }
        }

        foreach (var (item, registration) in _registered)
        {
            if (!wanted.TryGetValue(item, out var key) || key != registration.Key)
            {
                registration.Remove();
                _registered.Remove(item);
            }
        }

        foreach (var (item, key) in wanted)
        {
            if (_registered.ContainsKey(item) || window.Shortcuts.Contains(key))
            {
                continue;
            }

            var remove = window.Shortcuts.AddScoped(key, (_, args) =>
                item.InvokeCommandAsync(args.Invocation, _open?.Submenu?.ShowingPopup));
            _registered.Add(item, (key, remove));
        }

        Invalidate(Affects.Measure | Affects.Paint);
    }

    /// <summary>Handles the pointer on a title: a press opens or closes its menu, hovering switches while one is open.</summary>
    internal void ItemPointer(MenuItem item, PointerRouteKind kind, PointerEventArgs e)
    {
        if (!item.CanTakeInput)
        {
            return;
        }

        if (kind == PointerRouteKind.Down && e.Button == PointerButton.Left)
        {
            if (new PopupOpener(item).TryToggle(e.Invocation)) { return; }

            OpenMenu(item, keyboard: false, e.Invocation);
            if (_open == item && item.Submenu?.ShowingPopup is { IsOpen: true } popup && Surface is { Host: { } host } surface)
            {
                var origin = surface.Router.CapturedPointerPress(e);
                _titlePress = origin == InputOrigin.None ? null : new(popup, host, origin, e.Gesture);
            }
            return;
        }

        if (kind == PointerRouteKind.Up && e.Button == PointerButton.Left)
        {
            ReleaseTitlePress(e);
            return;
        }

        if (kind == PointerRouteKind.Move && _open is not null && Surface?.Router.RoutedPointerHit(e) is MenuItem hit &&
            hit.Parent == this && _open != hit && hit.Submenu is not null && hit.CanTakeInput)
        {
            OpenMenu(hit, keyboard: _keyboard);
        }

        item.Invalidate(Affects.Paint);
    }

    private void ReleaseTitlePress(PointerEventArgs args)
    {
        var pending = _titlePress;
        _titlePress = null;
        if (pending is { } press && CurrentTitlePress(press) && press.Gesture == args.Gesture &&
            press.Host.Root.Router.HasPointerGesture(args) && press.Popup.HitPlacedPopup(args.WindowPosition) is MenuItem
            { Parent: Menu menu } target && menu.Root.ShowingPopup == press.Popup)
        {
            menu.Activate(target, keyboard: false, args.Invocation);
        }
    }

    internal void ActivateTouchTitle(MenuItem item, InvocationContext invocation)
    {
        if (!new PopupOpener(item).TryToggle(invocation)) { OpenMenu(item, keyboard: false, invocation); }
    }

    internal void ReleaseTitlePressInPopup(Menu menu, MenuItem target, PointerEventArgs args)
    {
        if (_titlePress is not { } press || !CurrentTitlePress(press) || menu.Root.ShowingPopup != press.Popup ||
            menu.Surface?.Router.ContinuingPointerPress(args) != press.Origin)
        {
            return;
        }

        _titlePress = null;
        menu.Activate(target, keyboard: false, args.Invocation);
    }

    private bool CurrentTitlePress(TitlePress press) =>
        Surface?.Host == press.Host && _open?.Submenu?.ShowingPopup == press.Popup && press.Popup.IsOpen &&
        press.Host.Root.Router.OwnsPointerGesture(press.Gesture);

    private readonly record struct TitlePress(Popup Popup, WindowHost Host, InputOrigin Origin, int Gesture);

    /// <summary>Moves to the neighbouring title's menu, as Left and Right in an open menu do; whether it moved.</summary>
    internal bool MoveFromMenu(int step)
    {
        if (_open is null)
        {
            return false;
        }

        _keyboardItem = _open;
        _keyboard = true;
        MoveKeyboard(step);
        return true;
    }

    /// <summary>Learns that the open menu closed: by Escape the keyboard stays on its title; otherwise the bar is left.</summary>
    internal void MenuClosed(Menu menu, PopupCloseReason reason)
    {
        if (_open?.Submenu != menu)
        {
            return;
        }

        var title = _open;
        _open = null;
        _titlePress = null;
        title.Invalidate(Affects.Paint);
        if (reason == PopupCloseReason.Escape && _keyboard)
        {
            _keyboardItem = title;
            Surface?.SetKeyboardNavigator(this);
            return;
        }

        Leave();
    }

    /// <summary>Highlights the first title and underlines access letters, or leaves the bar when it is already there.</summary>
    internal void ToggleKeyboard()
    {
        if (_keyboard)
        {
            Leave();
            return;
        }

        if (FirstTitle(0, 1) is not { } first)
        {
            return;
        }

        if (Surface?.SetKeyboardNavigator(this) != true)
        {
            return;
        }

        _keyboard = true;
        _keyboardItem = first;
        InvalidateTitles();
    }

    /// <summary>Opens the title whose access letter is <paramref name="letter"/>, as Alt with the letter does.</summary>
    /// <returns>Whether a title had the letter.</returns>
    internal bool OpenByAccess(char letter)
    {
        foreach (var child in _controls)
        {
            if (child is MenuItem { AccessKey: { } access } item && access == char.ToUpperInvariant(letter) && item.CanTakeInput)
            {
                if (!_keyboard)
                {
                    _keyboard = true;
                }

                OpenMenu(item, keyboard: true);
                return true;
            }
        }

        return false;
    }

    internal void OpenDesignMenu(MenuItem item, InvocationContext invocation, Action<Popup> shown)
    {
        if (_open?.Submenu is not { IsOpen: true }) { OpenMenu(item, keyboard: false, invocation, shown); }
    }

    private void OpenMenu(MenuItem item, bool keyboard, InvocationContext? invocation = null, Action<Popup>? shown = null)
    {
        if (item.Submenu is not { } menu)
        {
            return;
        }

        void CommitTitle()
        {
            _open = item;
            if (keyboard)
            {
                _keyboardItem = item;
            }
        }

        var previous = _open;
        Result<PlatformException> opened;
        if (previous?.Submenu is { IsOpen: true } active)
        {
            if (item == previous)
            {
                return;
            }
            opened = active.SwitchPresentation(menu, item, keyboard, CommitTitle);
        }
        else
        {
            opened = menu.OpenAt(item, item.LocalBounds, PopupSide.Below, keyboard, invocation,
                preserveParentFocus: shown is not null, shown: shown, opener: new(item));
            if (opened.IsSuccess && menu.IsOpen)
            {
                CommitTitle();
            }
        }

        if (!opened.IsSuccess && invocation?.Kind != InvocationKind.Accessibility && Surface?.Host is { } host)
        {
            host.Application.Boundary.Observe(host.Application.ReportBuiltInFailureAsync(item, opened.Error));
        }
        InvalidateTitles();
    }

    private void MoveKeyboard(int step)
    {
        var from = _keyboardItem is null ? -1 : _controls.IndexOf(_keyboardItem);
        if (FirstTitle(from + step, step) is not { } next)
        {
            return;
        }

        if (_open is not null)
        {
            OpenMenu(next, keyboard: true);
        }
        else
        {
            _keyboardItem = next;
        }

        InvalidateTitles();
    }

    // The first enabled title from position start in direction step, wrapping, or null.
    private MenuItem? FirstTitle(int start, int step)
    {
        var count = _controls.Count;
        for (var moved = 0; moved < count; moved++)
        {
            var at = (((start + (step * moved)) % count) + count) % count;
            if (_controls[at] is MenuItem { Visible: true } item && item.CanTakeInput)
            {
                return item;
            }
        }

        return null;
    }

    // Leaves the keyboard mode, closing any open menu and returning focus where it was.
    private void Leave()
    {
        _keyboard = false;
        _keyboardItem = null;
        if (_open?.Submenu is { IsOpen: true } menu)
        {
            menu.Close();
        }

        _open = null;
        Surface?.EndKeyboardNavigation(this);

        InvalidateTitles();
    }

    private void InvalidateTitles()
    {
        Invalidate(Affects.Paint);
        foreach (var child in _controls)
        {
            child.Invalidate(Affects.Paint);
        }
    }

    private static void CollectShortcuts(Dictionary<MenuItem, Shortcut> shortcuts, Menu menu)
    {
        foreach (var child in menu.Controls)
        {
            if (child is not MenuItem item)
            {
                continue;
            }

            if (item.Submenu is { } submenu)
            {
                CollectShortcuts(shortcuts, submenu);
            }
            else if (item.Shortcut is { } shortcut)
            {
                shortcuts.Add(item, shortcut);
            }
        }
    }

    private void Unregister()
    {
        foreach (var registration in _registered.Values)
        {
            registration.Remove();
        }

        _registered.Clear();
    }
}
