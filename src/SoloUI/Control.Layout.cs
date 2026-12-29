using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI;

/// <content>Sizing, measuring and arranging: the layout half of a control.</content>
public abstract partial class Control
{
    private SizeF? _size;
    private SizeF? _minimumSize;
    private SizeF? _maximumSize;
    private Thickness? _margin;
    private Thickness? _padding;
    private Alignment? _horizontalAlignment;
    private Alignment? _verticalAlignment;
    private Edges? _dock;
    private Edges? _anchor;
    private RectangleF _bounds;
    private Rectangle _physicalBounds;
    private (long X, long Y) _layoutPhysicalOrigin;
    private (long X, long Y)? _lastScrollPixels;
    private bool _usesScrollPlacement;
    private int _layoutInputRevision;
    internal int DesignResizeRequestRevision { get; private set; }
    private PointF? _location;
    private SizeF _anchorParentSize;
    private RectangleF _lastSlot;
    private bool _lastSlotExact;
    private AlignmentArrangement _alignmentArrangement;
    private Edges? _settledDock;

    internal AlignmentArrangement SettledAlignment => _alignmentArrangement;
    internal Edges? SettledDock => _settledDock;

    /// <summary>
    /// Gets or sets where the control's own top left goes in its parent's content area, its margin outside it, when the parent
    /// places children by position: an undocked child of a panel or window. Docked children, stacks and grids place
    /// themselves and ignore it. Zero by default.
    /// </summary>
    /// <remarks>
    /// Equal locations mean equal placement, whatever the margin or theme. Anchors keep the distances to the anchored edges
    /// from the parent's size at the first arrangement after the location changed.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite.</exception>
    public PointF Location
    {
        get { ObservePosition("read Location during paint"); return _location ?? default; }
        set
        {
            VerifyMutable();
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A location is finite.");
            }

            SetLocationRequest(value);
        }
    }

    private void SetLocationRequest(PointF? value)
    {
        VerifyMutable();
        if (Location != value.GetValueOrDefault())
        {
            // Anchoring starts again from the parent's size at the next arrangement.
            _anchorParentSize = SizeF.Empty;
        }

        if (_location == value) return;
        if (RetainOnMove && _surface?.Host is { Graphics: not null } host)
        {
            host.Frame.Moving(this);
            // Layout invalidates both footprints. A new location alone does not change local content.
            SetResizePlacement(ref _location, value, Affects.Measure);
        }
        else SetResizePlacement(ref _location, value);
    }

    /// <summary>Gets or sets an explicit size in logical units, or <see cref="SizeF.Empty"/> to fit the content.</summary>
    /// <remarks>A control with an explicit size stops a layout change inside it from re-laying out its ancestors.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative or not finite.</exception>
    public SizeF Size
    {
        get => _size ?? default;
        set => SetResizePlacement(ref _size, ValidSize(value));
    }

    /// <summary>Gets or sets the smallest size layout gives the control, in logical units.</summary>
    /// <remarks>When it exceeds <see cref="MaximumSize"/> on an axis, the minimum wins.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative or not finite.</exception>
    public SizeF MinimumSize
    {
        get => _minimumSize ?? default;
        set => SetPlacement(ref _minimumSize, ValidSize(value));
    }

    /// <summary>Gets or sets the largest size layout gives the control; a zero dimension means no limit.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative or not finite.</exception>
    public SizeF MaximumSize
    {
        get => _maximumSize ?? default;
        set => SetPlacement(ref _maximumSize, ValidSize(value));
    }

    /// <summary>Gets or sets the space outside the control; unset, it comes from the theme for the control type.</summary>
    public Thickness Margin
    {
        get => _margin ?? DefaultMargin(LayoutMetrics);
        set => SetPlacement(ref _margin, value);
    }

    /// <summary>Gets or sets the space between the control's edges and its content; unset, it comes from the theme.</summary>
    public Thickness Padding
    {
        get => _padding ?? DefaultPadding(LayoutMetrics);
        set => Set(ref _padding, value, Affects.Measure | Affects.Paint);
    }

    /// <summary>Restores the theme margin.</summary>
    public void ResetMargin() => SetPlacement(ref _margin, null);

    /// <summary>Restores the theme padding.</summary>
    public void ResetPadding() => Set(ref _padding, null, Affects.Measure | Affects.Paint);

    /// <summary>Gets or sets where the control sits horizontally when a container gives it more room than it needs.</summary>
    public Alignment HorizontalAlignment
    {
        get => _horizontalAlignment ?? DefaultHorizontalAlignment();
        set => SetPlacement(ref _horizontalAlignment, Defined(value));
    }

    /// <summary>Gets or sets where the control sits vertically when a container gives it more room than it needs.</summary>
    public Alignment VerticalAlignment
    {
        get => _verticalAlignment ?? DefaultVerticalAlignment();
        set => SetPlacement(ref _verticalAlignment, Defined(value));
    }

    /// <summary>Gets the horizontal alignment used when no value is declared.</summary>
    protected virtual Alignment DefaultHorizontalAlignment() => Alignment.Start;

    /// <summary>Gets the vertical alignment used when no value is declared.</summary>
    protected virtual Alignment DefaultVerticalAlignment() => Alignment.Start;

    /// <summary>Gets or sets the parent edge the control docks to, or <see cref="Edges.Fill"/>, for windows and panels.</summary>
    /// <remarks>Docked controls take space in their parent's child order, the first taking the outer edge. Dock wins over Anchor.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not None, one edge or Fill.</exception>
    public Edges Dock
    {
        get => _dock ?? default;
        set
        {
            if (value is not (Edges.None or Edges.Left or Edges.Top or Edges.Right or Edges.Bottom or Edges.Fill))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Dock takes one edge, Fill or None.");
            }

            SetPlacement(ref _dock, value);
        }
    }

    /// <summary>Gets or sets the parent edges the control keeps its distance to as the parent resizes, for windows and panels.</summary>
    /// <remarks>Defaults to <c>Edges.Left | Edges.Top</c>. Opposite edges stretch the control; neither keeps it centred.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a combination of the four edges.</exception>
    public Edges Anchor
    {
        get => _anchor ?? (Edges.Left | Edges.Top);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNotEqual((int)(value & ~Edges.Fill), 0, nameof(value));
            SetPlacement(ref _anchor, value);
        }
    }

    /// <summary>Gets the bounds layout gave the control, relative to its parent, in logical units.</summary>
    public RectangleF Bounds { get { ObservePosition("read Bounds during paint"); return _bounds; } }

    /// <summary>Gets the control's own area for painting: its size at the local origin.</summary>
    public RectangleF LocalBounds => new(PointF.Empty, _bounds.Size);

    /// <summary>Converts a point in this showing's surface coordinates to the control's local coordinates.</summary>
    public PointF SurfaceToLocal(PointF point)
    {
        ObservePosition("read surface coordinates during paint");
        return new(point.X - AbsoluteLogicalOrigin.X, point.Y - AbsoluteLogicalOrigin.Y);
    }

    /// <summary>Gets the size the control asked for in its last measure, margin included.</summary>
    public SizeF DesiredSize => _desiredSize;

    /// <summary>Gets the control's painted area in window physical pixels, rounded with the shared edge rule.</summary>
    internal Rectangle PhysicalBounds => _physicalBounds;

    // The ancestor clip in this control's coordinates, independent of transient damage.
    internal RectangleF VisibleLocalBounds
    {
        get
        {
            Rectangle clip = WindowFrame.ClipOf(this);
            if (clip == PhysicalBounds) { return LocalBounds; }
            if (clip.Width <= 0 || clip.Height <= 0) { return RectangleF.Empty; }
            float scale = Surface?.Scale ?? 1;
            return new((clip.X - PhysicalBounds.X) / scale, (clip.Y - PhysicalBounds.Y) / scale,
                clip.Width / scale, clip.Height / scale);
        }
    }

    internal (long X, long Y) LayoutPhysicalOrigin => _layoutPhysicalOrigin;

    internal bool HasExactLayoutSlot(RectangleF slot) => _lastSlotExact && _lastSlot == slot;

    /// <summary>Gets whether both dimensions are explicit, which stops layout changes inside the control from climbing past it.</summary>
    internal bool HasExplicitSize => Size.Width > 0 && Size.Height > 0;

    private ThemeMetrics LayoutMetrics => EffectiveTheme.Metrics;

    internal Rectangle ProjectChildDeviceBounds(RectangleF placement) =>
        PhysicalRectangle(placement, _surface?.Scale ?? 1f, _layoutPhysicalOrigin);

    internal Rectangle ProjectExactChildSlot(RectangleF slot, Rectangle owner, float scale) =>
        PhysicalRectangle(ExactPlacement(slot), scale, (owner.X, owner.Y));

    // A container may assign a width different from the measure offer or authored width.
    internal bool HasWidthDependentAutoHeight => Size.Height <= 0 && HasWidthDependentHeight;

    internal virtual bool HasWidthDependentHeight => false;

    internal virtual float HeightForArrangedWidth(float width, float measuredHeight) => measuredHeight;

    internal float HeightForSlotWidth(float x, float width, float measuredHeight) =>
        HasWidthDependentAutoHeight && float.IsFinite(width)
            ? HeightForPlacement(ExactPlacement(new RectangleF(x, 0, width, 0)), measuredHeight) : measuredHeight;

    internal float HeightForAlignedWidth(float x, float width, SizeF desired, Alignment? horizontal = null)
    {
        if (!HasWidthDependentAutoHeight || !float.IsFinite(width)) { return desired.Height; }
        var slot = new RectangleF(x, 0, width, 0);
        var placement = AlignedPlacement(slot, horizontal ?? HorizontalAlignment, Alignment.Start, Size, desired);
        return HeightForPlacement(placement, desired.Height);
    }

    internal delegate float ReadAlignedHeight(Control child, float x, float width, Alignment? alignment);

    internal static float SettledAlignedHeight(Control child, float x, float width, Alignment? alignment) =>
        child.HeightForAlignedWidth(x, width, child.DesiredSize, alignment);

    private float HeightForPlacement(RectangleF placement, float measuredHeight) =>
        HeightForArrangedWidth(ResponsiveWidth(placement, Surface?.Scale ?? 1f), measuredHeight);

    private static float ResponsiveWidth(RectangleF placement, float scale) =>
        LayoutRounding.LogicalEdge(PhysicalRectangle(placement, scale, default).Width, scale);

    /// <summary>Places the control in <paramref name="slot"/>, relative to its parent, and arranges its content.</summary>
    /// <param name="slot">The room the parent gives, margin included.</param>
    public void Arrange(RectangleF slot) => ArrangeAligned(slot, horizontal: null, vertical: null);

    /// <summary>Arranges like <see cref="Arrange"/>, with a container's alignment replacing the control's own on an axis.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void ArrangeAligned(RectangleF slot, Alignment? horizontal, Alignment? vertical,
        (long X, long Y)? scrollPixels = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var horizontalAlignment = horizontal ?? HorizontalAlignment;
        var verticalAlignment = vertical ?? VerticalAlignment;
        _lastSlot = slot;
        _lastSlotExact = false;
        _settledDock = null;
        _alignmentArrangement = AlignmentArrangement.Aligned |
            (horizontal.HasValue ? AlignmentArrangement.HorizontalOverride : AlignmentArrangement.None) |
            (vertical.HasValue ? AlignmentArrangement.VerticalOverride : AlignmentArrangement.None);
        _lastScrollPixels = scrollPixels;
        var desired = _desiredSize;
        if (verticalAlignment != Alignment.Stretch)
        {
            desired.Height = HeightForAlignedWidth(slot.X, slot.Width, desired, horizontalAlignment);
        }
        SetBounds(AlignedPlacement(slot, horizontalAlignment, verticalAlignment, Size, desired), scrollPixels);
        if (Visible)
        {
            ArrangeContent(Bounds.Size);
        }

        _layoutDirty = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private RectangleF AlignedPlacement(RectangleF slot, Alignment horizontalAlignment, Alignment verticalAlignment,
        SizeF requested, SizeF desired)
    {
        var margin = Margin;
        var room = new RectangleF(
            slot.X + margin.Left,
            slot.Y + margin.Top,
            MathF.Max(0, slot.Width - margin.Horizontal),
            MathF.Max(0, slot.Height - margin.Vertical));
        var wanted = new SizeF(
            MathF.Max(0, desired.Width - margin.Horizontal), MathF.Max(0, desired.Height - margin.Vertical));
        var stretchWidth = horizontalAlignment == Alignment.Stretch && requested.Width <= 0;
        var stretchHeight = verticalAlignment == Alignment.Stretch && requested.Height <= 0;
        var width = stretchWidth ? room.Width : MathF.Min(wanted.Width, room.Width);
        var height = stretchHeight ? room.Height : MathF.Min(wanted.Height, room.Height);
        var size = Constrain(new SizeF(width, height));
        var x = room.X + Offset(room.Width - size.Width, (int)horizontalAlignment);
        var y = room.Y + Offset(room.Height - size.Height, (int)verticalAlignment);
        return new RectangleF(x, y, size.Width, size.Height);
    }

    /// <summary>Places the control exactly in <paramref name="slot"/>, margin included, ignoring its alignment.</summary>
    /// <remarks>Size limits still apply to children. The native surface determines the root's size.</remarks>
    internal void ArrangeExact(RectangleF slot, Edges? dockPlacement = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lastSlot = slot;
        _lastSlotExact = true;
        _settledDock = dockPlacement;
        _alignmentArrangement = AlignmentArrangement.Exact;
        _lastScrollPixels = null;
        SetBounds(ExactPlacement(slot));
        if (Visible)
        {
            ArrangeContent(Bounds.Size);
        }

        _layoutDirty = false;
    }

    private RectangleF ExactPlacement(RectangleF slot)
    {
        var margin = Margin;
        var room = new SizeF(MathF.Max(0, slot.Width - margin.Horizontal), MathF.Max(0, slot.Height - margin.Vertical));
        // A compositor may configure a size outside the window's requested limits.
        var size = _surface?.Root == this ? room : Constrain(room);
        return new RectangleF(slot.X + margin.Left, slot.Y + margin.Top, size.Width, size.Height);
    }

    /// <summary>
    /// Gets the placement of this control's margin box in its parent's content area, from <see cref="Location"/> and its
    /// desired size, with the parent content size its anchors are relative to, or empty when not taken yet.
    /// </summary>
    internal RectangleF AnchorPlacement(out SizeF parentSize)
    {
        var margin = Margin;
        parentSize = _anchorParentSize;
        return new RectangleF(Location.X - margin.Left, Location.Y - margin.Top, DesiredSize.Width, DesiredSize.Height);
    }

    /// <summary>Records the parent content size the anchors are relative to.</summary>
    internal void SetAnchorParentSize(SizeF parentSize) => _anchorParentSize = parentSize;

    /// <summary>Forgets the parent size the anchors were relative to, as when the control leaves its parent.</summary>
    internal void ForgetAnchorPlacement() => _anchorParentSize = SizeF.Empty;

    /// <summary>Measures the content: the children it lays out, its text, plus <see cref="Padding"/>.</summary>
    /// <param name="available">The room for content and padding, possibly infinite or zero along an axis.</param>
    /// <returns>The content size plus padding. The default is the padding alone.</returns>
    /// <remarks>Depends only on the control's state and <paramref name="available"/>; measure text with MeasureText.</remarks>
    protected virtual SizeF MeasureCore(SizeF available) => MeasureComposition(available);

    /// <summary>Arranges the content in the control's final <paramref name="size"/>; containers place their children here.</summary>
    /// <param name="size">The control's arranged size.</param>
    protected virtual void ArrangeCore(SizeF size)
    {
    }

    /// <summary>Gets the margin a control of this type gets when <see cref="Margin"/> is not set.</summary>
    /// <param name="metrics">The theme metrics in effect.</param>
    /// <returns>The default margin; zero unless a control type overrides it.</returns>
    protected virtual Thickness DefaultMargin(ThemeMetrics metrics) => Thickness.Zero;

    /// <summary>Gets the padding a control of this type gets when <see cref="Padding"/> is not set.</summary>
    /// <param name="metrics">The theme metrics in effect.</param>
    /// <returns>The default padding; zero unless a control type overrides it.</returns>
    protected virtual Thickness DefaultPadding(ThemeMetrics metrics) => Thickness.Zero;

    /// <summary>
    /// Lays out what changed below this control: a control marked for measure is measured with its last offered room and
    /// arranged again in its last slot; otherwise only its children that need layout are visited.
    /// </summary>
    internal void LayoutChanges()
    {
        if (!_layoutDirty)
        {
            return;
        }

        if (_measureDirty)
        {
            Measure(_lastAvailable, _measuredAtSurfaceSize);
            if (_lastSlotExact)
            {
                ArrangeExact(_lastSlot, _settledDock);
            }
            else
            {
                ArrangeAligned(_lastSlot, horizontal: null, vertical: null, _lastScrollPixels);
            }

            return;
        }

        foreach (var child in Children)
        {
            child.LayoutChanges();
        }

        _layoutDirty = false;
    }

    private void SetResizePlacement<T>(ref T field, T value, Affects affects = Affects.Measure | Affects.Paint)
    {
        VerifyMutable();
        if (EqualityComparer<T>.Default.Equals(field, value)) { return; }
        DesignResizeRequestRevision = unchecked(DesignResizeRequestRevision + 1);
        SetPlacement(ref field, value, affects);
    }

    // A placement property decides where the control sits in its parent, so the parent lays out again even when this
    // control is a size boundary; only changes inside a boundary stop at it.
    private protected void SetPlacement<T>(ref T field, T value, Affects affects = Affects.Measure | Affects.Paint)
    {
        if (Set(ref field, value, affects))
        {
            InvalidateParentPlacement();
            OnPlacementChanged();
        }
    }

    // A uniform parent paints independently of its children. Layout damages their old and new footprints.
    private void InvalidateParentPlacement()
    {
        if (_parent is not { } parent) return;
        bool local = parent.IsPlainPainter && !parent.HasVisualComposition;
        parent.Invalidate(local ? Affects.Measure : Affects.Measure | Affects.Paint);
    }

    /// <summary>Lets a framework type react to a placement change, such as a window resizing its native window.</summary>
    private protected virtual void OnPlacementChanged()
    {
    }

    // Application layout code runs inside the frame's event boundary: an exception is reported and the content takes no
    // room, so the frame and its bookkeeping go on.
    private SizeF MeasureContent(SizeF available)
    {
        try
        {
            return MeasureCore(available);
        }
        catch (Exception exception) when (exception is not ResourceUnavailableException { IsFrameworkFailure: true } &&
            ReportLayoutFailure(exception))
        {
            return SizeF.Empty;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ArrangeContent(SizeF size)
    {
        _awaitingExposure = Parent is not null && Surface?.Viewport is { } viewport && !PhysicalBounds.IntersectsWith(viewport);
        if (_awaitingExposure) { return; }
        // An ancestor may reuse its measure and arrange us directly instead of taking LayoutChanges.
        // A fixed size stops invalidation going up, but the children still need their new measurements.
        if (_measureDirty && HasExplicitSize && !float.IsNaN(_lastAvailable.Width))
        {
            Measure(_lastAvailable, _measuredAtSurfaceSize);
        }
        try
        {
            ArrangeCore(size);
            ArrangeComposition(size);
        }
        catch (Exception exception) when (exception is not ResourceUnavailableException { IsFrameworkFailure: true } &&
            ReportLayoutFailure(exception))
        {
        }
    }

    // Reports to the running application; without one, as when layout is called directly, the exception propagates.
    private static bool ReportLayoutFailure(Exception exception)
    {
        if (Application.Current is not { } application)
        {
            return false;
        }

        application.Boundary.ReportCaught(exception);
        return true;
    }

    /// <summary>Marks the control to be measured again, for the frame.</summary>
    internal void MarkMeasureDirty() => _measureDirty = true;

    /// <summary>Gets whether the control itself must be measured again.</summary>
    internal bool IsMeasureDirty => _measureDirty;

    // Sections 12 and 15: edges round from absolute window coordinates, and Bounds reports the rounded edges in logical
    // units relative to the parent's rounded origin, so layout, clips, hit testing and local drawing share every edge.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SetBounds(RectangleF bounds, (long X, long Y)? scrollPixels = null)
    {
        var surface = _surface;
        var scale = surface?.Scale ?? 1f;
        var origin = _parent?._layoutPhysicalOrigin ?? default;
        _usesScrollPlacement = scrollPixels.HasValue || _parent?._usesScrollPlacement == true;
        Rectangle rounded;
        if (_usesScrollPlacement) { rounded = PlaceScrolledBounds(bounds, scale, scrollPixels.GetValueOrDefault()); }
        else
        {
            rounded = PhysicalRectangle(bounds, scale, origin);
            // Floating layers move in whole device pixels. A fractional pointer must not alternate
            // between two widths or heights and reflow the contents of an unchanged layer.
            if (RetainOnMove && _location.HasValue && surface?.Host is { Graphics: not null })
            {
                rounded = PhysicalRectangle(new RectangleF(PointF.Empty, bounds.Size), scale, (rounded.X, rounded.Y));
            }
            _layoutPhysicalOrigin = (rounded.X, rounded.Y);
            _absoluteLogicalOrigin = new PointF(LayoutRounding.LogicalEdge(rounded.X, scale), LayoutRounding.LogicalEdge(rounded.Y, scale));
            _bounds = new RectangleF((float)((rounded.X - origin.X) / (double)scale), (float)((rounded.Y - origin.Y) / (double)scale),
                LayoutRounding.LogicalEdge(rounded.Width, scale), LayoutRounding.LogicalEdge(rounded.Height, scale));
        }
        var physical = Visible ? rounded : Rectangle.Empty;
        // Section 14: content that only translates with a scrolled viewport keeps its pixels, which the frame copies. Every
        // placement during one translation is judged against where the control was when the translation began, so a
        // control placed several times counts as translated only if it ends exactly one move from its start.
        if (surface is { TranslatingViewport: { } viewport } && IsBelow(viewport))
        {
            if (_translationSeen != surface.TranslationStamp)
            {
                _translationSeen = surface.TranslationStamp;
                _translationStart = _physicalBounds;
            }

            if (IsTranslationOf(_translationStart, physical, surface.Translation))
            {
                _physicalBounds = physical;
                TranslatedIn = surface.TranslationStamp;
                return;
            }

            // Edge case: it moved otherwise after all, so it no longer counts and its starting place is damaged too.
            if (TranslatedIn == surface.TranslationStamp)
            {
                TranslatedIn = 0;
                surface.AddDamage(_translationStart);
            }
        }

        if (physical != _physicalBounds)
        {
            surface?.AddPlacementDamage(this, _physicalBounds);
            surface?.AddPlacementDamage(this, physical);
            surface?.GeometryChanged();
            _physicalBounds = physical;
        }
    }

    private PointF _absoluteLogicalOrigin;

    /// <summary>
    /// Gets the window translation in which this control ended exactly one recorded scroll move from where it began.
    /// </summary>
    internal int TranslatedIn { get; private set; }

    // The translation in which the control was first placed, and its physical bounds before that placement.
    private int _translationSeen;
    private Rectangle _translationStart;

    private static bool IsTranslationOf(Rectangle start, Rectangle physical, Point move) =>
        !start.IsEmpty && physical == new Rectangle(start.X + move.X, start.Y + move.Y, start.Width, start.Height);

    private bool IsBelow(Control ancestor)
    {
        for (var current = _parent; current is not null; current = current._parent)
        {
            if (current == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    private PointF AbsoluteLogicalOrigin => _absoluteLogicalOrigin;

    // Add the parent's exact device origin. Reconstructing it as a float can flip a descendant across a half-pixel edge.
    private static Rectangle PhysicalRectangle(RectangleF bounds, float scale, (long X, long Y) origin) => Rectangle.FromLTRB(
        LayoutRounding.RoundPhysical(LayoutRounding.TranslatedEdge(bounds.X, 0, scale, origin.X)),
        LayoutRounding.RoundPhysical(LayoutRounding.TranslatedEdge(bounds.Y, 0, scale, origin.Y)),
        LayoutRounding.RoundPhysical(LayoutRounding.TranslatedEdge(bounds.X, bounds.Width, scale, origin.X)),
        LayoutRounding.RoundPhysical(LayoutRounding.TranslatedEdge(bounds.Y, bounds.Height, scale, origin.Y)));

    private static float Offset(float slack, int alignment) => alignment switch
    {
        1 => slack / 2,
        2 => slack,
        _ => 0,
    };

    // Section 12: the maximum applies first and the minimum last, so when the two conflict the minimum wins.
    private SizeF Constrain(SizeF size)
    {
        var width = MaximumSize.Width > 0 ? MathF.Min(size.Width, MaximumSize.Width) : size.Width;
        var height = MaximumSize.Height > 0 ? MathF.Min(size.Height, MaximumSize.Height) : size.Height;
        width = MathF.Max(width, MinimumSize.Width);
        height = MathF.Max(height, MinimumSize.Height);
        return new SizeF(MathF.Max(0, width), MathF.Max(0, height));
    }

    private static SizeF ValidSize(SizeF value)
    {
        if (!(value.Width >= 0 && value.Height >= 0 && float.IsFinite(value.Width) && float.IsFinite(value.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A size must be finite and not negative.");
        }

        return value;
    }

    private static T Defined<T>(T value)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The value is not defined.");
        }

        return value;
    }
}
