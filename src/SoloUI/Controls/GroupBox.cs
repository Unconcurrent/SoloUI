using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;
using Font = SoloUI.Text.Font;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI.Controls;

// Design: GroupBox.
// Look: 1 px Border frame; the title, SmallFont MutedForeground, sits in the top line two spacing units from the start
//   with the line broken behind it; content padded two spacing units. No fill unless BackColor is set.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
/// <summary>A titled frame around related controls.</summary>
public partial class GroupBox : Control
{
    private readonly ContentSlot<Control> _slot;
    private readonly TextDocument _document = new();
    private readonly TitlePart _titlePart;
    private readonly ValueChangeEvent<EventArgs> _textChanged;
    private SizeF _titleSize;

    /// <summary>Gets the immutable description of the title, content and events.</summary>
    public static new DesignTable<GroupBox> DesignInfo { get; } =
        DesignTable.Extend<GroupBox>(Control.DesignInfo, static () => new GroupBox())
            .Value(nameof(Text), static box => box.Text, static (box, value) => box.Text = value,
                static (GroupBox box, out string value) => (value = box.Text).Length != 0,
                static box => box.Text = "", CodeWriters.StringLiteral)
            .Slot(nameof(Content), static box => box.Content, static (box, value) => box.Content = value)
            .CodeOnly(nameof(TextSelectable), "The design property SelectionBoundary represents all selection modes.")
            .Event<EventArgs>(nameof(TextChanged), static (box, handler) => box.TextChanged += handler,
                static (box, handler) => box.TextChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty group box without a title.</summary>
    public GroupBox()
    {
        _slot = new(this);
        _titlePart = new(this, _document) { Trimming = TextTrimming.CharacterEllipsis };
        _textChanged = new(this, DeliverTextChanged);
        Composition.Add(new FramePart(this), CompositionLayer.Content);
        Composition.Add(_titlePart, CompositionLayer.Content);
        Composition.BindChangeNotification(_document, _textChanged);
        Focusable = true;
        PointerFocusable = false;
        TabStop = false;
    }

    /// <summary>Occurs after the committed title changes.</summary>
    public event UIHandler<EventArgs> TextChanged
    {
        add => _textChanged.Add(value);
        remove => _textChanged.Remove(value);
    }

    /// <summary>Gets or sets the title shown in the frame's top edge. An empty title leaves the frame unbroken.</summary>
    public string Text
    {
        get => _document.GetText();
        set
        {
            VerifyPartOwnerAccess();
            ArgumentNullException.ThrowIfNull(value);
            _document.Replace(0, _document.Length, value);
        }
    }

    /// <summary>Gets or sets whether text in the frame participates in selection.</summary>
    public bool TextSelectable
    {
        get => SelectionBoundary != TextSelectionBoundary.Disabled;
        set => SelectionBoundary = value ? TextSelectionBoundary.Unrestricted : TextSelectionBoundary.Disabled;
    }

    /// <summary>Gets or sets the control inside the frame, or null for none.</summary>
    public Control? Content
    {
        get => _slot.Content;
        set => _slot.Set(value);
    }

    /// <summary>Runs before subscribers to a title change.</summary>
    protected virtual ValueTask OnTextChanged(EventArgs e) => default;

    /// <summary>Uses two spacing units on every side.</summary>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(2 * metrics.SpacingUnit);

    /// <summary>Measures the child, frame and title.</summary>
    protected override SizeF MeasureCore(SizeF available)
    {
        _titleSize = SizeF.Empty;
        if (_document.Length != 0)
        {
            SizeF unbounded = new(float.PositiveInfinity, float.PositiveInfinity);
            _titlePart.Prepare(new(this, EffectiveTheme, Font, Surface?.Scale ?? 1, unbounded, isPainting: false));
            _titleSize = _titlePart.Measure(unbounded);
        }

        return MeasureGroup(available);
    }

    internal bool CanProjectGroup => GetType() == typeof(GroupBox) &&
        CompositionIfAny?.Parts.Count(entry => entry.Part is VisualPart) == 2;

    internal SizeF MeasureGroup(SizeF available, Func<Control, SizeF, SizeF>? measure = null)
    {
        var (horizontal, vertical) = Chrome();
        var room = new SizeF(MathF.Max(0, available.Width - horizontal), MathF.Max(0, available.Height - vertical));
        var content = Content is { } child ? measure?.Invoke(child, room) ?? child.Measure(room) : SizeF.Empty;
        float titleNeeds = _titleSize.Width == 0 ? 0 : _titleSize.Width + (2 * TitleLeft);
        return new(MathF.Max(content.Width + horizontal, titleNeeds), content.Height + vertical);
    }

    internal override bool HasWidthDependentHeight => Content is { Visible: true, HasWidthDependentAutoHeight: true };

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        HeightForGroupWidth(width, measuredHeight, SettledAlignedHeight);

    internal float HeightForGroupWidth(float width, float measuredHeight, ReadAlignedHeight aligned)
    {
        if (Content is not { } child) { return measuredHeight; }
        var area = ContentArea(new SizeF(width, 0));
        float height = aligned(child, area.X, area.Width, Alignment.Stretch);
        return ProjectedDesiredSize(new SizeF(width, height + Chrome().Vertical)).Height;
    }

    /// <summary>Places the content inside the frame and padding.</summary>
    protected override void ArrangeCore(SizeF size)
    {
        var area = ContentArea(size);
        Content?.ArrangeAligned(area, Alignment.Stretch, Alignment.Stretch);
    }

    internal Rectangle? ProjectToolboxContent(Control sample, SizeF size) =>
        Content is null && HasExplicitSize
            ? ProjectFixedToolboxChild(sample, ContentArea(LocalBounds.Size), size, Alignment.Stretch, Alignment.Stretch)
            : null;

    internal RectangleF ContentArea(SizeF size)
    {
        float border = Metrics.BorderWidth;
        Thickness padding = Padding;
        var (horizontal, vertical) = Chrome();
        return new(border + padding.Left, TopBand + padding.Top,
            MathF.Max(0, size.Width - horizontal), MathF.Max(0, size.Height - vertical));
    }

    /// <summary>Uses an I-beam over title text that belongs to a selection scope.</summary>
    protected override Input.Cursor? CursorAt(PointF localPoint)
        => Cursor ?? (Surface is { } surface && surface.TextSelection.Order.Contains(_titlePart.SelectionMember)
            && _titlePart.TryHit(localPoint, out _) ? Input.Cursor.IBeam : null);

    private ThemeMetrics Metrics => EffectiveTheme.Metrics;
    private float TitleLeft => 2 * Metrics.SpacingUnit;
    private float TopBand => MathF.Max(Metrics.BorderWidth, _titleSize.Height);

    private RectangleF TitleBounds => ReadTitleBounds(LocalBounds, _titleSize, TitleLeft);

    private static RectangleF ReadTitleBounds(RectangleF bounds, SizeF title, float inset) =>
        new(bounds.X + inset, bounds.Y, MathF.Min(title.Width, MathF.Max(0, bounds.Width - (2 * inset))), title.Height);

    internal void PaintResize(in PaintContext context, RectangleF bounds)
    {
        var title = ReadTitleBounds(bounds, _titleSize, TitleLeft);
        PrepareFrame(bounds, title, context.Theme.Metrics, context.StateColor(context.Theme.Border)).Paint(context.Canvas);
        if (title.Width > 0 && context.Canvas.Text is { } renderer)
        {
            _titlePart.PaintDesignMove(this, context, renderer, title);
        }
    }

    internal void PaintEmptyToolboxGroup(Canvas canvas, Control destination, RectangleF bounds)
    {
        using var appearance = new ToolboxAppearanceScope(this, destination);
        var theme = destination.EffectiveTheme;
        var metrics = theme.Metrics;
        var font = ResolveFont(theme.SmallFont);
        string text = Text;
        var size = text.Length > 0 ? canvas.MeasureString(text, font, new(float.PositiveInfinity, float.PositiveInfinity)) : SizeF.Empty;
        var title = ReadTitleBounds(bounds, size, 2 * metrics.SpacingUnit);
        PrepareFrame(bounds, title, metrics, theme.Border).Paint(canvas);
        if (title.Width > 0)
        {
            canvas.DrawString(text, font, title, ResolveForeColor(theme.MutedForeground), trimming: TextTrimming.CharacterEllipsis);
        }
    }

    private (float Horizontal, float Vertical) Chrome()
    {
        float border = Metrics.BorderWidth;
        Thickness padding = Padding;
        return ((2 * border) + padding.Horizontal, TopBand + border + padding.Vertical);
    }

    private ValueTask DeliverTextChanged(object sender, EventArgs args) => OnTextChanged(args);

    private sealed class TitlePart(GroupBox box, TextSource source) : TextPart(source, typeof(TitlePart))
    {
        public override void Arrange(RectangleF bounds) => base.Arrange(box.TitleBounds);

        private protected override Font FontFor(Control owner, Theme theme, Font effective) => owner.ResolveFont(theme.SmallFont);
        private protected override Color ForegroundFor(Control owner, Theme theme) => owner.ResolveForeColor(theme.MutedForeground);
    }

    private sealed class FramePart(GroupBox box) : VisualPart(typeof(FramePart))
    {
        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context) =>
            PrepareFrame(box.LocalBounds, box.TitleBounds, context.Theme.Metrics, context.StateColor(context.Theme.Border))
                .Paint(context.Canvas);
    }

    private static FrameFills PrepareFrame(RectangleF bounds, RectangleF title, ThemeMetrics metrics, Color line)
    {
        float border = metrics.BorderWidth;
        float top = MathF.Max(0, (title.Height - border) / 2);
        float side = MathF.Max(0, bounds.Height - top);
        float right = MathF.Max(0, bounds.Width - border);
        float bottom = MathF.Max(0, bounds.Height - border);
        var leftSide = new Visuals.RectangleFill(new(bounds.X, bounds.Y + top, border, side), line);
        var rightSide = new Visuals.RectangleFill(new(bounds.X + right, bounds.Y + top, border, side), line);
        var baseRule = new Visuals.RectangleFill(new(bounds.X, bounds.Y + bottom, bounds.Width, border), line);
        if (title.Width <= 0)
        {
            return new(leftSide, rightSide, baseRule, new(new(bounds.X, bounds.Y + top, bounds.Width, border), line), default);
        }
        float gapStart = MathF.Max(bounds.Left, title.Left - metrics.SpacingUnit);
        float gapEnd = MathF.Min(bounds.Right, title.Right + metrics.SpacingUnit);
        return new(leftSide, rightSide, baseRule,
            new(new(bounds.X, bounds.Y + top, gapStart - bounds.Left, border), line),
            new(new(gapEnd, bounds.Y + top, MathF.Max(0, bounds.Right - gapEnd), border), line));
    }

    private readonly record struct FrameFills(Visuals.RectangleFill Left, Visuals.RectangleFill Right, Visuals.RectangleFill Bottom,
        Visuals.RectangleFill Top, Visuals.RectangleFill AfterTitle)
    {
        internal void Paint(Canvas canvas)
        {
            Left.Paint(canvas);
            Right.Paint(canvas);
            Bottom.Paint(canvas);
            Top.Paint(canvas);
            AfterTitle.Paint(canvas);
        }
    }
}
