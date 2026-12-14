using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Text;
using Font = SoloUI.Text.Font;

namespace SoloUI.Visuals;

/// <summary>Presents a text source using the owning control's style and the surface's shared layout and selection.</summary>
public partial class Text : VisualPart
{
    private RectangleF _bounds;
    private TextRenderer? _renderer;
    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Pin _prepared;
    private RowTextBatch? _rowBatch;
    private TextSelectionMember? _selectionMember;
    private IDisposable? _sourceDependency;
    private TextWrapping _wrapping;
    private TextTrimming _trimming;
    private Alignment _horizontalAlignment;
    private Alignment _verticalAlignment;

    /// <summary>Creates a text presentation with its own layout over the supplied source.</summary>
    public Text(TextSource source) : this(source, typeof(Text)) { }

    internal Text(TextSource source, Type translationInvariantType) : base(translationInvariantType)
    {
        ArgumentNullException.ThrowIfNull(source);
        Source = source;
    }

    /// <summary>Gets the source. Its content can be shared with other presentations.</summary>
    public TextSource Source { get; }

    /// <summary>Gets or sets the wrapping mode for this presentation.</summary>
    public TextWrapping Wrapping
    {
        get => _wrapping;
        set => Set(ref _wrapping, Defined(value), Affects.Measure | Affects.Paint);
    }

    /// <summary>Gets or sets the trimming mode for this presentation.</summary>
    public TextTrimming Trimming
    {
        get => _trimming;
        set => Set(ref _trimming, Defined(value), Affects.Paint);
    }

    /// <summary>Gets or sets horizontal text alignment.</summary>
    public Alignment HorizontalAlignment
    {
        get => _horizontalAlignment;
        set => Set(ref _horizontalAlignment, TextAlignment(value), Affects.Paint);
    }

    /// <summary>Gets or sets vertical text alignment.</summary>
    public Alignment VerticalAlignment
    {
        get => _verticalAlignment;
        set => Set(ref _verticalAlignment, TextAlignment(value), Affects.Paint);
    }

    /// <summary>Gets the logical copy separator preceding this presentation in reading order.</summary>
    public string CopySeparator
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    } = "\n";

    internal RectangleF Bounds => _bounds;
    internal EditProjection? Projection { get; set; }
    internal bool IsSelectionContent { get; init; } = true;
    internal bool TintWithState { get; init; } = true;
    internal bool Underline { get; init; }
    internal bool Scrollable { get; init; }
    internal bool TabularDigits { get; set; }
    internal PointF ScrollOffset { get; set; }

    private TextSource LayoutSource => Projection is { Active: true } view ? view : Source;
    private TextStyles? LayoutStyles => Projection is { Active: true } ? null : Styles;
    private protected virtual TextStyles? Styles => null;
    private protected virtual Font FontFor(Control owner, Theme theme, Font effective) => effective;
    private protected virtual Color ForegroundFor(Control owner, Theme theme) => owner.ForeColor;

    internal TextSelectionMember SelectionMember
    {
        get
        {
            var owner = Owner ?? throw new InvalidOperationException("Adopt a text presentation before selecting it.");
            if (_selectionMember is not { } member || !ReferenceEquals(member.Control, owner))
            {
                _selectionMember = member = new(owner, this, Source);
            }
            return member;
        }
    }

    /// <inheritdoc/>
    public override void Prepare(PreparationContext context)
    {
        ReleasePreparation();
        var renderer = context.TextRenderer
            ?? throw new InvalidOperationException("Preparing text requires a live surface.");
        float width = context.IsPainting ? _bounds.Width : context.Available.Width;
        TextTrimming trimming = context.IsPainting ? Trimming : TextTrimming.None;
        Font font = FontFor(context.Owner, context.Theme, context.Font);
        PrepareTrailingIcon(context.Theme.Metrics, font.Size, width);
        TextLayoutOptions options = LayoutOptions(renderer, font, width - _trailingWidth, trimming);
        if (!context.IsPainting && !Scrollable && float.IsPositiveInfinity(width) &&
            LayoutSource is TextDocument { HasHardBreaks: false, Length: > 512 } document &&
            LayoutStyles is null && options.LineHeight.HasValue)
        {
            _intrinsicSize = (_intrinsic ??= new()).Measure(renderer, document, font, options);
            return;
        }
        RowTextBatch? rowBatch = BeginRowPreparation(context.Owner, renderer);
        try
        {
            using var layout = PrepareLayout(renderer, font, options, rowBatch,
                height: context.IsPainting ? _bounds.Height : context.Available.Height);
            _prepared = layout.Retain();
            _renderer = renderer;
        }
        catch
        {
            rowBatch?.Abort();
            throw;
        }
    }

    /// <inheritdoc/>
    public override SizeF Measure(SizeF available)
    {
        try
        {
            if (_intrinsicSize is { } natural) { return new(natural.Width + _trailingWidth, natural.Height); }
            TextLayoutBuffer layout = _prepared.Value;
            _rowBatch?.Complete();
            return new((float)layout.Width + _trailingWidth, (float)layout.Height);
        }
        finally { ReleasePreparation(); }
    }

    /// <inheritdoc/>
    public override void Arrange(RectangleF bounds) => _bounds = bounds;

    /// <inheritdoc/>
    public override void Paint(in PaintContext context) => PaintText(context);

    private protected void PaintText(in PaintContext context, Color? foreground = null)
    {
        try
        {
            var owner = Owner ?? throw new InvalidOperationException("Adopt a text presentation before painting it.");
            var renderer = _renderer ?? throw new InvalidOperationException("Prepare the text presentation before painting it.");
            TextLayoutBuffer layout = _prepared.Value;
            PaintPrepared(owner, context, renderer, layout, _bounds, Placement(layout), foreground);
            _rowBatch?.Complete();
        }
        finally { ReleasePreparation(); }
    }

    private void PaintPrepared(Control owner, in PaintContext context, TextRenderer renderer, TextLayoutBuffer layout,
        RectangleF bounds, DevicePoint origin, Color? resolvedForeground)
    {
        Color foreground = resolvedForeground ?? ResolveInk(owner, context);
        (Color Fill, Color Ink) paired = default;
        int first = 0;
        int last = 0;
        if (Projection is not { HasPreedit: true } && _selectionMember is { } member && owner.Surface is { } surface
            && surface.TextSelection.TryGetSlice(member, out int start, out int length))
        {
            first = DisplayOffset(start, TextAffinity.Backward);
            last = DisplayOffset(start + length, TextAffinity.Forward);
            var colors = context.Theme.ResolveTextSelection(surface.FocusedControl?.HasKeyboardFocus == true, foreground);
            if (colors.Ink.IsEmpty) { PaintRange(context, layout, bounds, origin, first, last - first, colors.Fill); }
            else { paired = colors; }
        }
        if (!paired.Ink.IsEmpty && !context.Theme.HasShippedSelectedTextForeground)
        {
            var clips = PaintAuthoredHighlights(context.Canvas, layout, origin, bounds, first, last, paired.Fill);
            renderer.DrawPreparedSelection(context.Canvas, layout, bounds, foreground, origin, clips, paired.Ink);
        }
        else
        {
            renderer.DrawPreparedAt(context.Canvas, layout, bounds, foreground, origin);
            if (!paired.Ink.IsEmpty) { PaintSelectedLines(context, renderer, layout, bounds, origin, first, last, paired); }
        }
        if (Underline)
        {
            PaintRange(context, layout, bounds, origin, 0, layout.DocumentLength, foreground, underline: true);
        }
        PaintTrailingIcon(context.Canvas, layout, bounds, origin, foreground);
        if (Projection is { HasPreedit: true } projected)
        {
            var (preeditStart, preeditLength) = projected.PreeditRange();
            PaintRange(context, layout, bounds, origin, preeditStart, preeditLength, foreground, underline: true);
        }
    }

    private Color ResolveInk(Control owner, in PaintContext context)
    {
        var ink = ForegroundFor(owner, context.Theme);
        return TintWithState ? context.StateTextColor(ink) : ink;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleasePreparation();
            RetireRowPreparation();
            _sourceDependency?.Dispose();
            _sourceDependency = null;
            _selectionMember = null;
        }
        base.Dispose(disposing);
    }

    internal override void Adopted() => _sourceDependency = Source.Subscribe(ApplyChange, PublishChange);

    internal override void Released()
    {
        ReleasePreparation();
        RetireRowPreparation();
        _sourceDependency?.Dispose();
        _sourceDependency = null;
        _selectionMember = null;
    }

    private void ApplyChange(TextChange change)
    {
        Control owner = Owner ?? throw new InvalidOperationException("A source dependency must belong to an adopted part.");
        Styles?.Apply(change);
        owner.Invalidate(Affects.Measure | Affects.Paint);
        owner.Surface?.TextSelection.ApplyChange(change);
    }

    private void PublishChange() => Owner?.Surface?.TextSelection.PublishChange();

    internal bool TryHit(PointF local, out TextHitTest hit, bool clamp = false)
    {
        hit = default;
        if (!TryPrepareHitLayout(local, clamp, out var prepared)) { return false; }
        using (prepared)
        {
            TextLayoutBuffer layout = prepared.Value;
            hit = CommitHit(layout.Geometry.HitTest(HitPoint(local, layout)));
            return clamp || hit.IsInside;
        }
    }

    internal bool ContainsTextAt(PointF local)
    {
        if (!TryPrepareHitLayout(local, clamp: false, out var prepared)) { return false; }
        using (prepared)
        {
            TextLayoutBuffer layout = prepared.Value;
            return TextGeometry.IsInsidePreparedLine(layout.Lines, HitPoint(local, layout));
        }
    }

    internal bool TryGetInputIndex(PointF local, out int index)
    {
        index = default;
        if (!TryPrepareHitLayout(local, clamp: false, out var prepared)) { return false; }
        using (prepared)
        {
            TextLayoutBuffer layout = prepared.Value;
            return layout.Geometry.TryGetInputIndex(HitPoint(local, layout), out index);
        }
    }

    internal bool ContainsInputRangeAt(PointF local, int start, int length)
    {
        if (!TryGetInputIndex(local, out int index)) { return false; }
        if (Projection is { Active: true } projection) { index = projection.ToCommitted(index, TextAffinity.Forward); }
        return index >= start && index - start < length;
    }

    private bool TryPrepareHitLayout(PointF local, bool clamp, out TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease prepared)
    {
        prepared = default;
        if (Owner is not { Surface.TextRenderer: { } renderer } owner || LayoutSource.Length == 0
            || (!clamp && !_bounds.Contains(local)))
        {
            return false;
        }
        Font font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        var options = LayoutOptions(renderer, font, _bounds.Width, Trimming);
        prepared = PrepareLayout(renderer, font, options);
        return true;
    }

    private PointF HitPoint(PointF local, TextLayoutBuffer layout)
    {
        var origin = Placement(layout);
        return new((float)(local.X - origin.X), (float)(local.Y - origin.Y));
    }

    internal (int Start, int Length) VisualLineAt(int index)
    {
        if (Owner is not { Surface.TextRenderer: { } renderer } owner)
        {
            throw new InvalidOperationException("Selecting a visual line requires a live surface.");
        }
        Font font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        var options = LayoutOptions(renderer, font, _bounds.Width, Trimming);
        using var prepared = PrepareLayout(renderer, font, options);
        BufferLine line = prepared.Value.Lines[index];
        if (IsHorizontalWindow(prepared.Value)) { return (0, prepared.Value.DocumentLength); }
        int first = CommittedOffset(line.Start, TextAffinity.Forward);
        int last = CommittedOffset(line.Start + line.ConsumedLength, TextAffinity.Backward);
        return (first, last - first);
    }

    internal RectangleF CaretBounds(int offset, TextAffinity affinity)
        => ProjectedCaretBounds(DisplayOffset(offset, affinity), affinity);

    internal RectangleF InputCaretBounds(int offset, TextAffinity affinity)
    {
        int display = Projection is { HasPreedit: true } view ? view.DisplayCaret(offset, affinity) : DisplayOffset(offset, affinity);
        return ProjectedCaretBounds(display, affinity);
    }

    internal bool TryGetInputBounds(Platform.TextInputRange requested, out Platform.TextInputRange covered, out RectangleF bounds)
    {
        covered = default;
        bounds = default;
        if (Owner is not { Surface.TextRenderer: { } renderer } owner) { return false; }
        Font font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        var options = LayoutOptions(renderer, font, _bounds.Width, Trimming);
        using var prepared = PrepareLayout(renderer, font, options, focus: requested.Start);
        TextLayoutBuffer layout = prepared.Value;
        if (!layout.Geometry.TryGetInputBounds(requested, out covered, out bounds)) { return false; }
        var origin = Placement(layout);
        bounds.Offset((float)origin.X, (float)origin.Y);
        return true;
    }

    private RectangleF ProjectedCaretBounds(int offset, TextAffinity affinity)
    {
        if (Owner is not { Surface.TextRenderer: { } renderer } owner) { return RectangleF.Empty; }
        Font font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        var options = LayoutOptions(renderer, font, _bounds.Width, Trimming);
        using var prepared = PrepareLayout(renderer, font, options, focus: offset);
        TextLayoutBuffer layout = prepared.Value;
        var origin = Placement(layout);
        var caret = layout.Geometry.GetCaretBounds(offset, affinity);
        caret.Offset((float)origin.X, (float)origin.Y);
        caret.Width = 1;
        return caret;
    }

    internal TextHitTest MoveCaret(int offset, TextAffinity affinity, SoloUI.Input.Key key, ref float? preferredX)
    {
        if (Owner is not { Surface.TextRenderer: { } renderer } owner) { return new(offset, 0, false, affinity); }
        Font font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        var options = LayoutOptions(renderer, font, _bounds.Width, Trimming);
        using var prepared = PrepareLayout(renderer, font, options, focus: DisplayOffset(offset, affinity));
        TextLayoutBuffer layout = prepared.Value;
        TextGeometry geometry = layout.Geometry;
        RectangleF caret = geometry.GetCaretBounds(DisplayOffset(offset, affinity), affinity);
        var at = geometry.HitTest(new(caret.X, caret.Y + (caret.Height / 2)));
        if (key is SoloUI.Input.Key.Home or SoloUI.Input.Key.End)
        {
            preferredX = null;
            BufferLine current = layout.Lines[at.LineIndex];
            var side = key == SoloUI.Input.Key.Home ? TextAffinity.Forward : TextAffinity.Backward;
            int index = IsHorizontalWindow(layout)
                ? side == TextAffinity.Forward ? 0 : layout.DocumentLength
                : side == TextAffinity.Forward ? current.Start : current.Start + current.Length;
            return new(CommittedOffset(index, side), at.LineIndex, true, side);
        }

        int lineIndex = Math.Clamp(at.LineIndex + (key == SoloUI.Input.Key.Up ? -1 : 1), 0, layout.Lines.Length - 1);
        BufferLine line = layout.Lines[lineIndex];
        preferredX ??= caret.X;
        return CommitHit(geometry.HitTest(new(preferredX.Value, (float)(line.Y + (line.Height / 2)))));
    }

    internal SizeF MeasureDisplayed(float width)
    {
        if (Owner is not { Surface.TextRenderer: { } renderer } owner) { return SizeF.Empty; }
        Font font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        using var prepared = PrepareLayout(renderer, font, LayoutOptions(renderer, font, width, Trimming));
        return new((float)prepared.Value.Width, (float)prepared.Value.Height);
    }

    private DevicePoint Placement(TextLayoutBuffer layout) => Placement(layout, _bounds, ScrollOffset);

    private DevicePoint Placement(TextLayoutBuffer layout, RectangleF bounds, PointF scroll, Alignment? alignment = null)
    {
        Alignment horizontal = Scrollable && layout.Width > bounds.Width ? Alignment.Start : alignment ?? HorizontalAlignment;
        Alignment vertical = Scrollable && layout.Height > bounds.Height ? Alignment.Start : VerticalAlignment;
        DevicePoint at = TextRenderer.Placement(bounds, layout.Width, layout.Height, horizontal, vertical);
        return new(at.X - scroll.X, at.Y - scroll.Y);
    }

    private static bool IsHorizontalWindow(TextLayoutBuffer layout) =>
        layout.Options.Wrapping == TextWrapping.NoWrap && layout.Characters.Length < layout.DocumentLength &&
        layout.Count == 1 && layout.Height == layout.Lines[0].Height;

    private DocumentViewport? _viewport;
    private SingleLineViewport? _horizontal;
    private IntrinsicAdvance? _intrinsic;
    private SizeF? _intrinsicSize;

    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease PrepareLayout(TextRenderer renderer, Font font,
        TextLayoutOptions options, RowTextBatch? rowBatch = null, int focus = -1, float? height = null)
    {
        TextSource source = LayoutSource;
        if (!Scrollable && source.Length > 512 && LayoutStyles is null &&
            DisplayText.CanClip(options, height ?? _bounds.Height))
        {
            using var read = source.Read();
            if (options.Wrapping == TextWrapping.Wrap || source is TextDocument { HasHardBreaks: false } ||
                HardLineBreak.Count(read.Span) == 0)
            {
                return renderer.PrepareDisplay(read.Span, font, options, height ?? _bounds.Height);
            }
        }
        if (Scrollable && options.Wrapping == TextWrapping.NoWrap && LayoutStyles is null &&
            source is TextDocument { HasHardBreaks: false, Length: > 512 } single)
        {
            return (_horizontal ??= new()).Prepare(renderer, single, font, options, ScrollOffset.X, _bounds.Width, focus);
        }
        if (Scrollable && source is TextDocument { HasHardBreaks: true } document && options.LineHeight.HasValue
            && LayoutStyles is null && document.Lines.Count > 1)
        {
            return (_viewport ??= new()).Prepare(renderer, document, font, options, ScrollOffset.Y, _bounds.Height, focus);
        }
        return renderer.Prepare(source, 0, source.Length, font, options, LayoutStyles, rowBatch);
    }

    private RowTextBatch? BeginRowPreparation(Control owner, TextRenderer renderer)
    {
        for (Control? control = Projection is null ? owner : null; control is not null; control = control.Parent)
        {
            if (control is { RowOperationPin: not null, Parent: VirtualItemsView view })
            {
                return RowTextBatch.Begin(ref _rowBatch, renderer.RowCacheIdentity, view.TextRecyclingGroup);
            }
        }
        RetireRowPreparation();
        return null;
    }

    private void RetireRowPreparation()
    {
        _rowBatch?.Retire();
        _rowBatch = null;
    }

    private int DisplayOffset(int offset, TextAffinity affinity)
        => Projection is { Active: true } view ? view.ToDisplay(offset, affinity) : offset;

    private int CommittedOffset(int offset, TextAffinity affinity)
        => Projection is { Active: true } view ? view.ToCommitted(offset, affinity) : offset;

    private TextHitTest CommitHit(TextHitTest hit)
        => new(CommittedOffset(hit.Index, hit.Affinity), hit.LineIndex, hit.IsInside, hit.Affinity);

    private TextLayoutOptions LayoutOptions(TextRenderer renderer, Font font, float width, TextTrimming trimming,
        Alignment? alignment = null)
    {
        float limit = Scrollable && Wrapping == TextWrapping.NoWrap ? float.PositiveInfinity : width;
        var options = renderer.ShortcutOptions(font, limit, Wrapping, trimming, alignment ?? HorizontalAlignment);
        options = options with { TabularDigits = TabularDigits };
        return LayoutStyles is { UsesFonts: true } ? options with { LineHeight = null } : options;
    }

    private void Set<T>(ref T storage, T value, Affects affects) where T : struct, Enum
    {
        if (Owner is { } owner) { owner.VerifyPartOwnerAccess(); }
        else { VerifyAvailable(); }
        if (EqualityComparer<T>.Default.Equals(storage, value)) { return; }
        storage = value;
        Owner?.Invalidate(affects);
    }

    private static T Defined<T>(T value) where T : struct, Enum => Enum.IsDefined(value)
        ? value : throw new ArgumentOutOfRangeException(nameof(value));

    private static Alignment TextAlignment(Alignment value) => value is Alignment.Start or Alignment.Center or Alignment.End
        ? value : throw new ArgumentOutOfRangeException(nameof(value));

    internal void ReleasePreparation()
    {
        _intrinsicSize = null;
        _prepared.Dispose();
        _renderer = null;
        _rowBatch?.Abort();
    }
}
