using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using SoloUI.Text;

namespace SoloUI;

/// <content>Painting: the background colour and the paint override.</content>
public abstract partial class Control
{
    private Color _backColor;
    private Color _foreColor;
    private Font? _font;

    /// <summary>Gets or sets the text and icon colour; <see cref="Color.Empty"/> uses the effective resolution.</summary>
    /// <remarks>
    /// Section 10: the control's own value, then the theme role its type uses through <see cref="DefaultForeColor"/>, then the
    /// parent's effective value, which carries an ancestor's explicit colour, and at the window the theme Foreground. A role
    /// beats an ancestor's colour, so a Primary button in a red-texted panel keeps PrimaryForeground.
    /// </remarks>
    public Color ForeColor
    {
        get => ResolveForeColor(Color.Empty);

        set => Set(ref _foreColor, value, Affects.Paint | Affects.Inherited);
    }

    /// <summary>Gets the resolved font, including before attachment; setting null clears the local request.</summary>
    [AllowNull]
    public Font Font
    {
        get => ResolveFont(null);
        set => Set(ref _font, value, Affects.Measure | Affects.Paint | Affects.Inherited);
    }

    internal Color ResolveForeColor(Color visualRole)
    {
        if (!_foreColor.IsEmpty) { return _foreColor; }
        if (!visualRole.IsEmpty) { return visualRole; }
        Theme theme = EffectiveTheme;
        var role = DefaultForeColor(theme);
        return !role.IsEmpty ? role : AppearanceParent?.ForeColor ?? theme.Foreground;
    }

    internal Font ResolveFont(Font? visualDefault)
    {
        Theme theme = EffectiveTheme;
        Font? typeDefault = visualDefault;
        for (Control? control = this; control is not null; control = control.AppearanceParent)
        {
            if (control._font is { } explicitFont) { return explicitFont; }
            typeDefault ??= control.DefaultFont(theme);
        }
        return typeDefault ?? theme.Font;
    }

    /// <summary>Gets or sets the background colour; <see cref="Color.Empty"/> uses the control type's theme role.</summary>
    /// <remarks>
    /// The background never inherits: the control's own value, then <see cref="DefaultBackColor"/>, otherwise transparent.
    /// When the effective colour is a colour, the default <see cref="OnPaintBackground"/> fills the control's bounds with it
    /// before <see cref="OnPaint"/>; a control that overrides that hook may shape the fill or leave it out.
    /// </remarks>
    public Color BackColor
    {
        get => _backColor.IsEmpty ? DefaultBackColor(EffectiveTheme) : _backColor;
        set => Set(ref _backColor, value, Affects.Paint);
    }

    private protected bool HasLocalColors => !_backColor.IsEmpty || !_foreColor.IsEmpty;

    /// <summary>
    /// Gets whether a subclass's own painting is only its background, adding nothing under or around its children, so
    /// what shows through it is uniform; false by default.
    /// </summary>
    /// <remarks>
    /// Return true only when the type draws nothing in OnPaint, keeps the default OnPaintBackground and adds no decoration
    /// in any of its modes. A scroll view over such controls can use their uniform background as its backdrop.
    /// </remarks>
    protected virtual bool PaintsOnlyBackground() => false;

    // A container subclass that changes layout alone still paints the same background.
    private bool? _basePaint;
    internal bool UsesBasePaint => _basePaint ??= this is global::SoloUI.Window
        // Both window painters are sealed. A derived colour or font role could still depend on hover.
        ? ((Func<Theme, Color>)DefaultForeColor).Method.DeclaringType == typeof(Window) &&
          ((Func<Theme, Color>)DefaultBackColor).Method.DeclaringType == typeof(Window) &&
          ((Func<Theme, Font?>)DefaultFont).Method.DeclaringType == typeof(Control)
        : ((PaintCallback)OnPaint).Method.DeclaringType == typeof(Control) &&
          ((PaintCallback)OnPaintBackground).Method.DeclaringType == typeof(Control) &&
          ((Func<Theme, Color>)DefaultForeColor).Method.DeclaringType == typeof(Control);

    internal virtual bool IsPlainPainter => false;

    internal virtual bool HasInvariantHoverPaint =>
        IsPlainPainter && !_readsHover && (this is not global::SoloUI.Window || UsesBasePaint) && !HasVisualComposition;

    /// <summary>Gets a count that changes whenever the control is attached or detached, alone or with an ancestor.</summary>
    internal int Attachment => _attachment;

    /// <summary>Gets whether the control paints nothing but its background, by framework knowledge or its own declaration.</summary>
    internal bool TryGetUniformBackground(out Color fill)
    {
        fill = default;
        bool composed = false;
        if (CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is not VisualPart) { continue; }
                if (composed || entry.Layer != CompositionLayer.Background || entry.Part is not Visuals.Box box
                    || !box.TryGetSolidFill(this, out fill)) { return false; }
                composed = true;
            }
        }

        if (composed) { return true; }
        if (!IsPlainPainter && !PaintsOnlyBackground()) { return false; }
        fill = BackColor;
        return true;
    }

    internal bool HasOpaqueScrollBackdrop()
    {
        if (!TryGetUniformBackground(out Color backdrop)) { return false; }
        return HasOpaqueScrollBackdrop(backdrop, PhysicalBounds);
    }

    private string? _scrollResult;
    private string? _repairPainter;
    private int _repairRow;
    internal string? ScrollCopyResult
    {
        get => _scrollResult;
        set { _scrollResult = value; _repairPainter = null; }
    }

    internal void RecordRepair(Control painter, string reason, int row = -1)
    {
        if (_scrollResult != "Copied") { return; }
        _scrollResult = reason;
        _repairPainter = string.IsNullOrEmpty(painter.Name) ? painter.GetType().Name : painter.Name;
        _repairRow = row;
    }

    // Format only when an inspector asks. Do not retain recycled controls.
    internal virtual string? DescribeScrollCopy() => _repairPainter is null ? _scrollResult :
        _repairRow < 0 ? $"Repair: {_repairPainter} {_scrollResult}" :
        $"Repair: row {_repairRow} ({_repairPainter}) {_scrollResult}";

    internal virtual void RepairScroll(SurfaceRoot window, Rectangle overlap) { }

    internal virtual Rectangle ScrollCopyArea => PhysicalBounds;

    internal virtual bool CanCopyScrollArea(Rectangle area) => HasOpaqueScrollBackdrop();

    internal bool HasOpaqueScrollBackdrop(Color backdrop, Rectangle area)
    {
        if (backdrop.A == 255) { return true; }

        // The parent's fill precedes its children. An earlier sibling can show through the viewport above that fill.
        return backdrop.IsEmpty && Parent is { } parent
            && parent.TryGetUniformBackground(out Color parentFill) && parentFill.A == 255
            && !HasEarlierSiblingOverlap(area);
    }

    internal bool HasEarlierSiblingOverlap(Rectangle area)
    {
        if (Parent is not { } parent) { return false; }
        foreach (Control sibling in parent.Children)
        {
            if (sibling == this) { return false; }
            if (sibling.Visible && sibling.PhysicalBounds.IntersectsWith(area)) { return true; }
        }
        // Without a position in the paint order there is no proof of an unobstructed background.
        return true;
    }

    internal bool HasVisualComposition => CompositionIfAny?.HasVisuals == true;

    /// <summary>Gets whether unchanged painting can move with the control by whole physical pixels.</summary>
    /// <remarks>
    /// Local drawing is the default. Invalidate whenever the result changes. Return false for window-relative
    /// or external state the framework cannot observe. Reading arranged position or another control's hover
    /// while painting also prevents reuse. A derived class inherits this contract.
    /// </remarks>
    protected virtual bool PaintTranslatesWithControl => true;

    /// <summary>Allows a GPU window to retain this control and its children as one layer during movement.</summary>
    /// <remarks>Opt in only for self-contained, locally painted content. Invalidate whenever the content changes.
    /// Explicitly positioned layers have a pixel-aligned origin and a size independent of that origin.
    /// The window keeps at most two visible layers, so a moving overlay can coexist with its owner.
    /// A change of scale or child layout invalidates the retained pixels.</remarks>
    protected virtual bool RetainOnMove => false;

    internal bool RetainsLayer => RetainOnMove && _location.HasValue;

    internal int PaintRevision { get; private set; }

    // Background, content and overlay contribute to one paint. Nested rendering restores its caller.
    [ThreadStatic] private static Control? _painter;
    private string? _positionRead;
    private bool _readsHover;
    internal bool ReadsOtherHover { get; private set; }

    internal readonly struct PaintScope : IDisposable
    {
        private readonly Control? _previous;
        internal PaintScope(Control owner, bool overlay, DamageRegion damage, Rectangle clip)
        {
            _previous = _painter;
            _painter = owner;
            // A bounded part skipped by this paint still owns its old pixels and their dependencies.
            if (!overlay && owner._positionRead is not null && damage.Covers(clip)) { owner._positionRead = null; }
        }

        public void Dispose() => _painter = _previous;
    }

    internal static void ObservePosition(string reason)
    {
        if (_painter is { } painter) { painter._positionRead ??= reason; }
    }

    private protected void ObserveFocus()
    {
        if (_painter is { } painter && painter != this && painter.Surface is { } surface)
        {
            surface.ObserveFocusPaint(painter);
        }
    }

    private void ObserveHover()
    {
        if (_painter is not { } painter) { return; }
        if (painter == this) { _readsHover = true; }
        else { painter.ReadsOtherHover = true; }
    }

    internal string? ScrollPaintRefusal()
    {
        if (_positionRead is not null) { return _positionRead; }
        if (ReadsOtherHover) { return "read another control's hover during paint"; }
        if (!PaintTranslatesWithControl) { return "declared stationary paint"; }
        if (CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is VisualPart { PaintTranslatesWithOwner: false }) { return "contains a stationary visual"; }
            }
        }
        return null;
    }

    /// <summary>Gets whether this control draws its keyboard focus indicator within its content.</summary>
    protected internal virtual bool PaintsOwnFocusIndicator => false;

    internal virtual bool PaintsDescendantKeyboardFocus => false;

    internal virtual void InvalidateFocusPaint() => Invalidate(Affects.Paint);

    internal virtual void InvalidateDescendantKeyboardFocus() => InvalidateFocusPaint();

    /// <summary>Gets the visible interaction state, in section 8 order: Disabled, Busy, Pressed, Hovered.</summary>
    /// <remarks>
    /// The activation sets Pressed only while it should show: a pointer press while the pointer is over the control, or a
    /// Space press wherever the pointer is.
    /// </remarks>
    internal VisualState VisualState
    {
        get
        {
            var flags = Flags;
            if (!IsEnabledInTree)
            {
                return VisualState.Disabled;
            }

            if ((flags & InteractionFlags.Busy) != 0)
            {
                return VisualState.Busy;
            }

            if ((flags & InteractionFlags.Pressed) != 0)
            {
                return VisualState.Pressed;
            }

            return (flags & InteractionFlags.Hovered) != 0 ? VisualState.Hovered : VisualState.Default;
        }
    }

    /// <summary>Paints legacy content after <see cref="OnPaintBackground"/> when the control has no visual part.</summary>
    /// <param name="context">The canvas, damaged area, theme and visible state for this frame.</param>
    /// <remarks>
    /// The frame uses composition once the control adopts a <see cref="VisualPart"/> in any layer. Move custom
    /// content drawing into a part owned by this control, typically in <see cref="CompositionLayer.Content"/>.
    /// Draw only through the canvas. Never set properties, invalidate, lay out, perform I/O or allocate in steady state;
    /// a change made here would only take effect in the next frame.
    /// </remarks>
    protected virtual void OnPaint(in PaintContext context)
    {
    }

    /// <summary>Gets the foreground role a control of this type uses when <see cref="ForeColor"/> is unset.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>A theme role, or <see cref="Color.Empty"/> to inherit the parent's effective foreground.</returns>
    protected virtual Color DefaultForeColor(Theme theme) => Color.Empty;

    /// <summary>Gets a type's default font role when neither it nor an ancestor has an explicit font request.</summary>
    /// <param name="theme">The current window theme.</param>
    /// <returns>A theme font role, or null to continue with an ancestor's default and finally the theme font.</returns>
    protected virtual Font? DefaultFont(Theme theme) => null;

    /// <summary>Gets the background a control of this type paints when <see cref="BackColor"/> is unset.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>A theme role, or <see cref="Color.Empty"/> for a transparent control.</returns>
    protected virtual Color DefaultBackColor(Theme theme) => Color.Empty;

    /// <summary>Paints the control for the frame: its background, then its content.</summary>
    internal void PaintForFrame(in PaintContext context)
    {
        OnPaintBackground(context);
        OnPaint(context);
    }

    /// <summary>Paints the legacy background before <see cref="OnPaint"/> when the control has no visual part.</summary>
    /// <param name="context">The paint context.</param>
    /// <remarks>
    /// By default it fills the control's bounds with the effective <see cref="BackColor"/>. For a composed control,
    /// adopt a <see cref="VisualPart"/> in <see cref="CompositionLayer.Background"/> to replace that fill with
    /// custom drawing. The same drawing rules as <see cref="OnPaint"/> apply.
    /// </remarks>
    protected virtual void OnPaintBackground(in PaintContext context) => PaintFrameBackground(context, LocalBounds);

    internal void PaintFrameBackground(in PaintContext context, RectangleF bounds)
    {
        var background = BackColor;
        if (!background.IsEmpty)
        {
            context.Canvas.FillRectangle(bounds, background);
        }
    }
}
