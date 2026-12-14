using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

/// <summary>A primary button with a separate action that opens an owned menu.</summary>
/// <remarks>Space and Enter invoke the primary action. Alt+Down opens the menu.</remarks>
public sealed class SplitButton : Button
{
    private readonly DropButton _drop;
    private Menu? _menu;

    internal bool AnchorMenuToIcon { get; init; }
    internal bool UsesWindowCaptionPalette { get; init; }

    private CaptionColors? CaptionPalette => UsesWindowCaptionPalette ? Window?.MergedBreezeCaptionColors : null;

    /// <inheritdoc/>
    protected override ButtonStyle DefaultStyle => !UsesWindowCaptionPalette ? base.DefaultStyle
        : CaptionPalette.HasValue ? ButtonStyle.Ghost : ButtonStyle.Secondary;

    /// <inheritdoc/>
    protected override Color DefaultForeColor(Theme theme) => CaptionPalette?.Foreground ?? base.DefaultForeColor(theme);

    internal bool UseIconOnlyHover
    {
        get;
        init
        {
            field = value;
            if (!value) { return; }
            _drop.PointerEnter += RepaintPrimaryArtwork;
            _drop.PointerLeave += RepaintPrimaryArtwork;
        }
    }

    private protected override bool? GhostArtworkHovered => UseIconOnlyHover ? IsPointerOver && !_drop.IsPointerOver : null;

    private ValueTask RepaintPrimaryArtwork(object sender, PointerEventArgs args)
    {
        Invalidate(Affects.Paint);
        return default;
    }

    /// <summary>Creates a button with no menu.</summary>
    public SplitButton()
    {
        _drop = new DropButton(this)
        {
            Icon = Lucide.Get("chevron-down"),
            Focusable = false,
            Visible = false,
        };
        Press.PointerRegion = point => _menu is null || point.X < _drop.Bounds.Left;
        AddPart(_drop, above: true);
        Composition.Add(new SegmentDivider(this), CompositionLayer.Overlay);
    }

    /// <summary>Gets the primary button declarations and the owned menu slot.</summary>
    public static new DesignTable<SplitButton> DesignInfo { get; } =
        DesignTable.Extend<SplitButton>(Button.DesignInfo, static () => new SplitButton())
            .Slot(nameof(Menu), static split => split.Menu, static (split, value) => split.Menu = value)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the menu opened by the trailing segment. A null value hides that segment.</summary>
    /// <remarks>The assigned menu is disposed with this button. Replacing it closes it and releases ownership.</remarks>
    /// <exception cref="InvalidOperationException">The menu is a context menu or already attached, open or owned.</exception>
    public Menu? Menu
    {
        get => _menu;
        set
        {
            VerifyMutable();
            if (_menu == value) { return; }
            value?.VerifyPartOwnerAccess();
            if (value is SoloUI.Controls.ContextMenu or { Parent: not null } or { IsOpen: true } or
                { OwnerItem: not null } or { SplitOwner: not null })
            {
                throw new InvalidOperationException("The split button needs an unattached menu.");
            }

            var previous = _menu;
            if (previous is not null) { previous.SplitOwner = null; }
            _menu = value;
            if (value is not null) { value.SplitOwner = this; }
            MenuChanged();
            previous?.Close();
        }
    }

    internal void ReleaseMenu(Menu menu)
    {
        if (_menu != menu) { return; }
        _menu = null;
        menu.SplitOwner = null;
        MenuChanged();
    }

    private void MenuChanged()
    {
        Press.CancelPointer();
        _drop.Press.CancelPointer();
        _drop.Visible = _menu is not null;
        Invalidate(Affects.Measure | Affects.Paint);
    }

    private protected override float TrailingContentWidth =>
        _menu is null ? 0 : Math.Max(Size.Height, EffectiveTheme.Metrics.ControlHeight);

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        _drop.ArrangeExact(DropSegment(size));
    }

    private RectangleF DropSegment(SizeF size)
    {
        float width = Math.Min(size.Width / 2, TrailingContentWidth);
        return new(size.Width - width, 0, width, size.Height);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (_menu is not null && e.Key == Key.Down && e.Modifiers == KeyModifiers.Alt)
        {
            e.Handled = true;
            return e.IsRepeat ? default : ToggleMenu(e.Invocation);
        }
        return base.OnKeyDown(e);
    }

    private ValueTask ToggleMenu(InvocationContext invocation)
    {
        if (_menu is not { } menu || !CanTakeInput || Surface?.Host is not { } host) { return default; }
        var opener = new PopupOpener(_drop);
        if (opener.TryToggle(invocation)) { return default; }
        bool keyboard = invocation.Kind == InvocationKind.Key;
        bool preserveParentFocus = !PointerFocusable && !keyboard;
        if (!preserveParentFocus) { _ = Focus(); }
        if (menu != _menu || !CanTakeInput || Surface?.Host != host) { return default; }
        var anchor = AnchorMenuToIcon ? new RectangleF(_drop.MenuIconCorner, SizeF.Empty) : LocalBounds;
        var opened = menu.OpenAt(this, anchor, PopupSide.Below, keyboard, invocation,
            preserveParentFocus: preserveParentFocus, opener: opener);
        return opened.IsSuccess ? default : host.Application.ReportBuiltInFailureAsync(this, opened.Error);
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        _menu?.Close();
        base.OnDetached(window);
    }

    private protected override CleanupFailures ReleaseFrameworkState()
    {
        var failures = base.ReleaseFrameworkState();
        if (_menu is { } menu)
        {
            _menu = null;
            menu.SplitOwner = null;
            failures.Capture(menu, static owned => owned.Dispose());
        }
        return failures;
    }

    private sealed class DropButton(SplitButton owner) : Button
    {
        internal PointF MenuIconCorner
        {
            get
            {
                var box = ArtworkBounds(LocalBounds, EffectiveTheme.Metrics.IconSize);
                // The Lucide chevron reaches x=18 and y=15 in its 24-unit box.
                const float halfStroke = Canvas.CatalogueIconStrokeWidth / 2;
                return new(Bounds.X + box.X + box.Width * (18f / 24) + halfStroke,
                    Bounds.Y + box.Y + box.Height * (15f / 24) + halfStroke);
            }
        }

        protected override ButtonStyle DefaultStyle => owner.Style == ButtonStyle.Ghost
            ? ButtonStyle.Ghost : ButtonStyle.Secondary;

        protected override Color DefaultForeColor(Theme theme) =>
            owner.CaptionPalette?.Foreground ?? base.DefaultForeColor(theme);

        private protected override bool? GhostArtworkHovered => owner.UseIconOnlyHover ? IsPointerOver : null;

        internal override bool UsesDefaultTouchActivation => false;

        protected override void OnTouchGesture(in TouchGesture gesture) => RunTouchCommand(in gesture, owner.ToggleMenu);

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button != PointerButton.Left) { return base.OnPointerDown(e); }
            // Grabbing menus need the pointer down's live provider authority.
            e.Handled = true;
            return owner.ToggleMenu(e.Invocation);
        }
    }

    private sealed class SegmentDivider(SplitButton owner) : VisualPart
    {
        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            if (owner.Style != ButtonStyle.Secondary || owner._menu is null) { return; }
            var segment = owner.DropSegment(owner.LocalBounds.Size);
            context.Canvas.FillRectangle(new RectangleF(segment.Left, segment.Height / 4,
                context.Theme.Metrics.BorderWidth, segment.Height / 2), context.Theme.Input);
        }
    }
}
