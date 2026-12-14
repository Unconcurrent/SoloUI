using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using SoloUI.Visuals;
using Font = SoloUI.Text.Font;

namespace SoloUI.Controls;

// Design: MenuItem.
// Look: MenuItemHeight high. An IconSize column at FieldPadding from the start holds the icon or, when Checked, a
//   check; text starts SpacingUnit after it. Shortcut text SmallFont MutedForeground at the end with 24 before it; a
//   submenu shows a SmallIconSize chevron-right there instead. End padding ButtonPadding. The highlighted item fills
//   Primary and turns text, shortcut and icon PrimaryForeground. Disabled items use the disabled text mix and never
//   highlight. Access letters are underlined only while the keyboard opened the menu or Alt is held. SPECIFICATION.md
//   wins on any conflict; sizes are logical units, colours are theme roles.
// Feel: Activates on release over the item and dismisses the chain when the command starts.
/// <summary>An item of a <see cref="Menu"/> or a <see cref="MenuBar"/> (section 22).</summary>
/// <remarks>
/// <para>
/// In <see cref="Text"/>, an ampersand marks the next letter as the access key and a doubled ampersand shows one. An item
/// with a <see cref="Submenu"/> opens it instead of raising Click. Activation starts <see cref="ButtonBase.Click"/>
/// with the actual input invocation, then dismisses the chain. An item stays Busy while a handler runs.
/// </para>
/// <para>
/// <see cref="Shortcut"/> is shown at the end of the item. Items under a window's <see cref="MenuBar"/> register it in the
/// window's shortcut table while attached, so the key and the item run the same Click; elsewhere it is only shown.
/// </para>
/// </remarks>
public partial class MenuItem : ButtonBase
{
    private const float _shortcutGap = 24;

    private string _text = string.Empty;
    private string _display = string.Empty;
    private int _accessIndex = -1;
    private bool _checked;
    private Menu? _submenu;
    private Shortcut? _shortcut;
    private string _shortcutText = string.Empty;
    private readonly Icon _check = Lucide.Get("check");
    private readonly Icon _chevron = Lucide.Get("chevron-right");
    private readonly PreparedPrimitives _visuals;
    private Icon? _icon;
    private float _endWidth;
    private HandlerList<EventArgs> _textChanged;
    private HandlerList<EventArgs> _checkedChanged;

    /// <summary>Creates an item without text. Menus take the keyboard themselves, so the item is not a Tab stop.</summary>
    public MenuItem()
    {
        Focusable = false;
        _visuals = new(PrepareLive);
        Composition.Add(_visuals, CompositionLayer.Content);
        PointerEnter += static (sender, _) =>
        {
            if (sender is MenuItem { Parent: Menu menu } item) { menu.ItemEntered(item); }
            return default;
        };
        PointerLeave += static (sender, _) =>
        {
            if (sender is MenuItem { Parent: Menu menu } item) { menu.ItemLeft(item); }
            return default;
        };
    }

    /// <summary>Creates an item with <paramref name="text"/>.</summary>
    /// <param name="text">The text, with an optional ampersand before the access letter.</param>
    public MenuItem(string text)
        : this() => Text = text;

    /// <summary>Gets the declarations and events for a reusable menu item.</summary>
    public static new DesignTable<MenuItem> DesignInfo { get; } =
        DesignTable.Extend<MenuItem>(ButtonBase.DesignInfo, static () => new MenuItem())
            .Value(nameof(Text), static item => item.Text, static (item, value) => item.Text = value,
                static (MenuItem item, out string value) => (value = item.Text).Length != 0,
                static item => item.Text = string.Empty, CodeWriters.StringLiteral)
            .Value(nameof(Checked), static item => item.Checked, static (item, value) => item.Checked = value,
                static (MenuItem item, out bool value) => value = item.Checked,
                static item => item.Checked = false, CodeWriters.Boolean)
            .Value(nameof(Shortcut), static item => item.Shortcut, static (item, value) => item.Shortcut = value,
                static (MenuItem item, out Shortcut? value) => (value = item.Shortcut).HasValue,
                static item => item.Shortcut = null, WriteShortcut)
            .Value(nameof(Icon), static item => item.Icon, static (item, value) => item.Icon = value,
                static (MenuItem item, out Icon? value) => (value = item.Icon) is not null,
                static item => item.Icon = null, CodeWriters.WriteIcon)
            .Slot(nameof(Submenu), static item => item.Submenu, static (item, value) => item.Submenu = value)
            .Event<EventArgs>(nameof(TextChanged), static (item, handler) => item.TextChanged += handler,
                static (item, handler) => item.TextChanged -= handler, isDefault: false)
            .Event<EventArgs>(nameof(CheckedChanged), static (item, handler) => item.CheckedChanged += handler,
                static (item, handler) => item.CheckedChanged -= handler, isDefault: false)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the optional artwork displayed beside the caption.</summary>
    public Icon? Icon { get => _icon; set => Set(ref _icon, value, Affects.Paint); }

    private static string WriteShortcut(DesignWriteContext context, Shortcut? value)
    {
        if (value is not { } shortcut)
        {
            return "null";
        }

        string modifiers = CodeWriters.WholeNumber(context, (int)shortcut.Modifiers);
        return $"new global::SoloUI.Shortcut(global::SoloUI.Input.Key.{shortcut.Key}, (global::SoloUI.Input.KeyModifiers){modifiers})";
    }

    /// <summary>Occurs after <see cref="Text"/> changed.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the item was disposed.</exception>
    public event UIHandler<EventArgs>? TextChanged
    {
        add
        {
            ThrowIfTerminal();
            _textChanged.Add(value);
        }

        remove => _textChanged.Remove(value);
    }

    /// <summary>Occurs after <see cref="Checked"/> changed.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the item was disposed.</exception>
    public event UIHandler<EventArgs>? CheckedChanged
    {
        add
        {
            ThrowIfTerminal();
            _checkedChanged.Add(value);
        }

        remove => _checkedChanged.Remove(value);
    }

    /// <summary>Gets or sets the text; an ampersand marks the access letter and a doubled ampersand shows one.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    /// <exception cref="ObjectDisposedException">The item is disposed.</exception>
    public string Text
    {
        get => _text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (Set(ref _text, value, Affects.Measure | Affects.Paint))
            {
                TextRevision++;
                (_display, _accessIndex) = ParseAccess(value);
                Parent?.Invalidate(Affects.Measure | Affects.Paint);
                SetterEvents.Raise(this, static item => item.RaiseTextChangedAsync());
            }
        }
    }

    /// <summary>Gets or sets whether the item shows a check. Activating the item does not change it; Click handlers do.</summary>
    /// <exception cref="ObjectDisposedException">The item is disposed.</exception>
    public bool Checked
    {
        get => _checked;
        set
        {
            if (Set(ref _checked, value, Affects.Paint))
            {
                CheckedRevision++;
                SetterEvents.Raise(this, static item => item.RaiseCheckedChangedAsync());
                FindPresentationOwnerWindow()?.ActiveDesignSurface?.MenuItemCheckChanged?.Invoke(this);
            }
        }
    }

    /// <summary>Gets or sets the menu this item opens instead of raising Click, or null.</summary>
    /// <exception cref="InvalidOperationException">The menu is another item's submenu, or a context menu.</exception>
    /// <exception cref="ObjectDisposedException">The item is disposed.</exception>
    public Menu? Submenu
    {
        get => _submenu;
        set
        {
            VerifyMutable();
            if (value == _submenu)
            {
                return;
            }

            value?.VerifyPartOwnerAccess();
            if (value is ContextMenu || value?.OwnerItem is not null || value?.SplitOwner is not null || ContainsItem(value, this))
            {
                throw new InvalidOperationException("The menu is already another item's submenu, or a context menu.");
            }

            var old = _submenu;
            _submenu = value;
            SubmenuRevision++;
            if (old is not null)
            {
                old.OwnerItem = null;
            }

            if (value is not null)
            {
                value.OwnerItem = this;
            }

            Invalidate(Affects.Measure | Affects.Paint);
            Parent?.Invalidate(Affects.Measure | Affects.Paint);
            CleanupFailures failures = default;
            if (old is not null)
            {
                failures.Capture(old, static menu => menu.Close());
            }

            failures.Capture(this, static item => item.MenuStructureChanged());
            failures.ThrowIfAny();
        }
    }

    internal void ReleaseSubmenu(Menu submenu)
    {
        if (_submenu == submenu)
        {
            _submenu = null;
            SubmenuRevision++;
            submenu.OwnerItem = null;
            Invalidate(Affects.Measure | Affects.Paint);
            MenuStructureChanged();
        }
    }

    private static bool ContainsItem(Menu? menu, MenuItem sought)
    {
        if (menu is not null)
        {
            foreach (var child in menu.Controls)
            {
                if (child is MenuItem item && (item == sought || ContainsItem(item.Submenu, sought)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Gets or sets the key shown at the end of the item, and run under a window's menu bar; null for none.</summary>
    /// <exception cref="ObjectDisposedException">The item is disposed.</exception>
    public Shortcut? Shortcut
    {
        get => _shortcut;
        set
        {
            if (Set(ref _shortcut, value, Affects.Measure | Affects.Paint))
            {
                ShortcutRevision++;
                // Formatted once here, so painting the item allocates nothing.
                _shortcutText = value?.ToString() ?? string.Empty;
                Parent?.Invalidate(Affects.Measure | Affects.Paint);
                MenuStructureChanged();
            }
        }
    }

    /// <summary>Gets the text as shown, without access-key ampersands.</summary>
    internal string DisplayText => _display;

    /// <summary>Gets the access letter, upper case, or null.</summary>
    internal char? AccessKey => _accessIndex >= 0 ? char.ToUpperInvariant(_display[_accessIndex]) : null;

    internal int CheckedRevision { get; private set; }
    internal int TextRevision { get; private set; }
    internal int ShortcutRevision { get; private set; }
    internal int SubmenuRevision { get; private set; }

    internal bool HasStockTitleComposition => CompositionIfAny is { Parts: [var visuals] } &&
        visuals.Part == _visuals && visuals.Layer == CompositionLayer.Content;

    private Window? FindPresentationOwnerWindow()
    {
        for (Control? current = this; current is not null;)
        {
            if (current.Window is { } window) { return window; }
            current = current is Menu { OwnerItem: { } owner } ? owner : current.Parent;
        }
        return null;
    }

    /// <summary>Gets the menu bar this item is a top item of, or the bar its menu chain hangs from, or null.</summary>
    internal MenuBar? Bar
    {
        get
        {
            for (Control? control = this; control is not null;)
            {
                switch (control)
                {
                    case MenuBar bar:
                        return bar;
                    case Menu { OwnerItem: { } owner }:
                        control = owner;
                        continue;
                    default:
                        control = control.Parent;
                        continue;
                }
            }

            return null;
        }
    }

    /// <summary>Runs when <see cref="Text"/> changed, before the <see cref="TextChanged"/> handlers.</summary>
    /// <param name="e">Empty arguments.</param>
    /// <returns>A task the framework observes.</returns>
    protected virtual ValueTask OnTextChanged(EventArgs e) => default;

    /// <summary>Runs when <see cref="Checked"/> changed, before the <see cref="CheckedChanged"/> handlers.</summary>
    /// <param name="e">Empty arguments.</param>
    /// <returns>A task the framework observes.</returns>
    protected virtual ValueTask OnCheckedChanged(EventArgs e) => default;

    private void PrepareLive(ref PreparedPrimitives.Commands parts, Theme theme, Font font, VisualState state)
    {
        var bounds = LocalBounds;
        if (Parent is MenuBar bar)
        {
            PrepareLiveBarTitle(ref parts, theme, font, state, bar, bounds);
            return;
        }

        var menu = Parent as Menu;
        if (menu is not null) { bounds.Width = menu.RowPaintWidth(this); }
        PrepareMenuRow(ref parts, theme, font, bounds, CanTakeInput && menu?.Highlighted == this,
            menu?.ShowsAccessKeys == true, _endWidth);
    }

    internal void PaintLiveBarTitle(in PaintContext context, MenuBar bar, RectangleF bounds)
    {
        PreparedPrimitives.Commands parts = default;
        PrepareLiveBarTitle(ref parts, context.Theme, context.Font, context.State, bar, bounds);
        parts.Paint(context);
    }

    private void PrepareLiveBarTitle(ref PreparedPrimitives.Commands parts, Theme theme, Font font, VisualState state,
        MenuBar bar, RectangleF bounds)
    {
        bool hovered = state is VisualState.Default or VisualState.Hovered ? state == VisualState.Hovered : IsPointerOver;
        PrepareBarTitle(ref parts, theme, font, state, bounds, CanTakeInput,
            bar.IsShowing(this) || hovered || bar.KeyboardItem == this, bar.ShowsAccessKeys);
    }

    private void PrepareMenuRow(ref PreparedPrimitives.Commands parts, Theme theme, Font font, RectangleF bounds,
        bool highlighted, bool showAccess, float endWidth)
    {
        var metrics = theme.Metrics;
        if (highlighted)
        {
            parts.Box(bounds, theme.Primary);
        }

        var color = ArtworkTint(theme);
        var muted = highlighted ? theme.PrimaryForeground : theme.MutedForeground;
        var icon = new RectangleF(metrics.FieldPadding, 0, metrics.IconSize, bounds.Height);
        if ((_checked ? _check : _icon) is { } artwork)
        {
            float side = Math.Min(metrics.IconSize, bounds.Height);
            parts.Artwork(new RectangleF(icon.X, (bounds.Height - side) / 2, side, side), color, artwork);
        }

        var left = icon.Right + metrics.SpacingUnit;
        float endRight = Math.Max(left, bounds.Width - metrics.ButtonPadding);
        float textWidth = Math.Max(0, endRight - left - endWidth);
        float endLeft = left + textWidth;
        var end = new RectangleF(endLeft, 0, endRight - endLeft, bounds.Height);
        if (_submenu is not null)
        {
            float side = Math.Min(metrics.SmallIconSize, Math.Min(end.Width, end.Height));
            parts.Artwork(new RectangleF(end.Right - side, (end.Height - side) / 2, side, side), muted, _chevron);
        }
        else if (_shortcut is not null)
        {
            parts.Text(end, muted, _shortcutText, theme.SmallFont, Alignment.End);
        }

        var caption = new RectangleF(left, 0, textWidth, bounds.Height);
        if (Parent is Menu { WrapItemCaptions: true })
        {
            parts.Text(caption, color, _display, font, Alignment.Start, wrapping: TextWrapping.Wrap);
        }
        else { PrepareCaption(ref parts, caption, font, color, showAccess); }
    }

    private static float BarTitleWidth(float textWidth, ThemeMetrics metrics) => (2 * metrics.FieldPadding) + textWidth;

    internal SizeF MeasureToolboxMenuRow(Menu menu, TextRenderer renderer)
    {
        using var appearance = new ToolboxAppearanceScope(this, menu);
        var metrics = menu.EffectiveTheme.Metrics;
        var text = renderer.Measure(_display, Font, new(float.PositiveInfinity, float.PositiveInfinity), TextWrapping.NoWrap);
        var width = MenuRowWidth(text.Width, metrics, endWidth: 0);
        return new(LayoutRounding.CeilingSize(width, renderer.Scale), LayoutRounding.CeilingSize(metrics.MenuItemHeight, renderer.Scale));
    }

    internal void PaintToolboxMenuRow(in PaintContext context, Menu menu, RectangleF bounds)
    {
        using var appearance = new ToolboxAppearanceScope(this, menu);
        using var clip = context.Canvas.ClipAt(bounds);
        var local = new PaintContext(context.Canvas, context.Damage, menu.EffectiveTheme, VisualState.Default, Font);
        PreparedPrimitives.Commands parts = default;
        PrepareMenuRow(ref parts, local.Theme, local.Font, new(PointF.Empty, bounds.Size),
            highlighted: false, showAccess: false, endWidth: 0);
        parts.Paint(local);
    }

    private static float MenuRowWidth(float text, ThemeMetrics metrics, float endWidth) =>
        metrics.FieldPadding + metrics.IconSize + metrics.SpacingUnit + text + endWidth + metrics.ButtonPadding;

    internal float MeasureToolboxTitle(MenuBar bar, TextRenderer renderer)
    {
        using var appearance = new ToolboxAppearanceScope(this, bar);
        var text = renderer.Measure(_display, Font, new(float.PositiveInfinity, float.PositiveInfinity), TextWrapping.NoWrap);
        return LayoutRounding.CeilingSize(BarTitleWidth(text.Width, bar.EffectiveTheme.Metrics), renderer.Scale);
    }

    internal void PaintToolboxTitle(in PaintContext context, MenuBar bar, RectangleF bounds, bool hovered)
    {
        using var appearance = new ToolboxAppearanceScope(this, bar);
        using var clip = context.Canvas.ClipAt(bounds);
        var local = new PaintContext(context.Canvas, context.Damage, bar.EffectiveTheme, VisualState.Default, Font);
        PreparedPrimitives.Commands parts = default;
        PrepareBarTitle(ref parts, local.Theme, local.Font, local.State, new(PointF.Empty, bounds.Size),
            enabled: true, hovered, showAccess: false);
        parts.Paint(local);
    }

    private void PrepareBarTitle(ref PreparedPrimitives.Commands parts, Theme theme, Font font, VisualState state,
        RectangleF bounds, bool enabled, bool hovered, bool showAccess)
    {
        if (enabled && hovered) { parts.Box(bounds, theme.StateColor(theme.Card, VisualState.Hovered)); }
        float padding = theme.Metrics.FieldPadding;
        var title = new RectangleF(padding, 0, MathF.Max(0, bounds.Width - (2 * padding)), bounds.Height);
        PrepareCaption(ref parts, title, font, enabled ? theme.Foreground : theme.StateTextColor(theme.Foreground, state),
            showAccess);
    }

    /// <summary>Hands a press inside a menu to the menu, which owns the gesture across its items.</summary>
    /// <param name="e">The pointer arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        HandToHost(PointerRouteKind.Down, e);
        return default;
    }

    /// <summary>Hands a move inside a menu to the menu, which moves the highlight and opens submenus.</summary>
    /// <param name="e">The pointer arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        HandToHost(PointerRouteKind.Move, e);
        return default;
    }

    /// <summary>Hands a release inside a menu to the menu, which activates the item under the pointer.</summary>
    /// <param name="e">The pointer arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        HandToHost(PointerRouteKind.Up, e);
        return default;
    }

    /// <summary>Drops the change handlers and the submenu link, as the item's disposal requires.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        _textChanged = default;
        _checkedChanged = default;
        var failures = base.ReleaseFrameworkState();
        if (_submenu is { } submenu)
        {
            submenu.OwnerItem = null;
            _submenu = null;
            SubmenuRevision++;
            failures.Capture(submenu, static menu => menu.Dispose());
        }

        return failures;
    }

    internal bool IsCommandEligible()
    {
        for (MenuItem? item = this; item is not null; item = (item.Parent as Menu)?.OwnerItem)
        {
            if (item.IsDisposingOrDisposed || !item.IsVisibleInTree || !item.IsEnabledInTree)
            {
                return false;
            }
        }

        return Window is not null ? CanTakeInput : Bar is { CanTakeInput: true };
    }

    internal Color ArtworkTint(Theme theme)
    {
        bool enabled = Window is null ? IsCommandEligible() : CanTakeInput;
        if (!enabled) { return theme.StateTextColor(theme.Foreground, Window is null ? VisualState.Disabled : VisualState); }
        return Parent is Menu menu && ReferenceEquals(menu.Highlighted, this) ? theme.PrimaryForeground : theme.Foreground;
    }

    internal async ValueTask InvokeCommandAsync(InvocationContext invocation, Popup? showing, ItemContextMenuTarget? target = null)
    {
        if (!IsCommandEligible())
        {
            return;
        }

        ValueTask<bool> pending = default;
        var failures = default(CleanupFailures);
        failures.Capture(this, item => pending = item.Press.InvokeFromPresenterAsync(invocation, target));
        var command = pending.AsTask();
        if (!failures.HasFailures && command.IsCompletedSuccessfully && !await command)
        {
            return;
        }

        if (showing is { IsOpen: true })
        {
            failures.Add(showing.CloseForCapturing(PopupCloseReason.Code));
        }

        try
        {
            await command;
        }
        catch (Exception error) when (failures.HasFailures)
        {
            var commandFailure = default(CleanupFailures);
            commandFailure.Add(error);
            commandFailure.Add(failures);
            commandFailure.ThrowIfAny();
            throw;
        }
        failures.ThrowIfAny();
    }

    /// <summary>Tells the menu bar above, if any, that items, submenus or shortcuts changed.</summary>
    internal void MenuStructureChanged() => Bar?.ItemsChanged();

    // An ampersand marks the next character; a doubled one is a literal ampersand.
    private static (string Display, int Access) ParseAccess(string text)
    {
        if (!text.Contains('&', StringComparison.Ordinal))
        {
            return (text, -1);
        }

        var display = new System.Text.StringBuilder(text.Length);
        var access = -1;
        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '&' && at + 1 < text.Length)
            {
                at++;
                if (text[at] != '&' && access < 0)
                {
                    access = display.Length;
                }
            }

            display.Append(text[at]);
        }

        return (display.ToString(), access);
    }

    // Inside a menu or bar, the host owns the pointer gesture across items, so the item's own press tracking stays out.
    private void HandToHost(PointerRouteKind kind, PointerEventArgs e)
    {
        switch (Parent)
        {
            case Menu when e.Button == PointerButton.Right && ContextMenuEntry is not null:
                break;
            case Menu menu:
                menu.ItemPointer(this, kind, e);
                e.Handled = true;
                break;
            case MenuBar bar:
                bar.ItemPointer(this, kind, e);
                e.Handled = true;
                break;
            default:
                break;
        }
    }

    private ValueTask RaiseTextChangedAsync() => RaiseWithHook(OnTextChanged(EventArgs.Empty), _textChanged);

    private ValueTask RaiseCheckedChangedAsync() => RaiseWithHook(OnCheckedChanged(EventArgs.Empty), _checkedChanged);

    private ValueTask RaiseWithHook(ValueTask hook, HandlerList<EventArgs> handlers)
    {
        if (!hook.IsCompletedSuccessfully)
        {
            return RaiseAfterAsync(hook, handlers);
        }

        _ = hook.AsTask();
        return handlers.RaiseAsync(this, EventArgs.Empty);
    }

    private async ValueTask RaiseAfterAsync(ValueTask hook, HandlerList<EventArgs> handlers)
    {
        await hook;
        await handlers.RaiseAsync(this, EventArgs.Empty);
    }
}
