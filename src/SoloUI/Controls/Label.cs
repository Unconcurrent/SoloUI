using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI.Controls;

// Design: Label.
// Look: Text only: no fill unless BackColor is set, no border, 0 horizontal and SpacingUnit vertical padding, so a
//   Label and a 26 field align on the same baseline. Foreground 13 by default. Alignment, wrapping and ellipsis
//   truncation as set. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Feel: I-beam over selectable text. A drag past the threshold or a double or triple click selects; a plain click
//   passes through to the container. Selected text uses the theme's text selection palette and its inactive fill
//   when the selection loses keyboard receipt.
/// <summary>Displays text within the surface's reading order without adding a Tab stop.</summary>
public partial class Label : Control
{
    private readonly TextDocument _document;
    private readonly TextPart _text;
    private readonly Selection _selection = new();
    private readonly ValueChangeEvent<EventArgs> _textChanged;

    /// <inheritdoc/>
    protected override bool DefaultFocusable => true;

    /// <inheritdoc/>
    protected override bool DefaultTabStop => false;

    /// <inheritdoc/>
    protected override bool DefaultPointerFocusable => HasActivation;

    internal override bool HasInvariantHoverPaint => HasStockDesignMoveLayout;

    internal bool HasDocumentText => _document.Length != 0;
    internal Visuals.Text MoveText => _text;

    internal void PaintToolboxLabel(in PaintContext context, Control destination, RectangleF bounds)
    {
        if (context.Canvas.Text is not { } renderer) { return; }
        using var appearance = new ToolboxAppearanceScope(this, destination);
        var projected = new PaintContext(context.Canvas, context.Damage, destination.EffectiveTheme, VisualState.Default, Font);
        var padding = Padding;
        var content = new RectangleF(bounds.Location + new SizeF(padding.Left, padding.Top), padding.Inset(bounds.Size));
        _text.PaintDesignMove(this, projected, renderer, content);
    }

    internal bool HasStockDesignMoveLayout =>
        GetType() == typeof(Label) && HasStockTextParts;

    internal bool HasStockStatusSegmentLayout => GetType() == typeof(StatusBarSegment) && HasStockTextParts;

    private bool HasStockTextParts =>
        Children.IsEmpty
        && CompositionIfAny is { Parts: [var text, var selection, var notification] }
        && text.Part == _text && text.Layer == CompositionLayer.Content
        && selection.Part == _selection && selection.Layer == CompositionLayer.Content
        && notification.Part is not VisualPart;

    /// <summary>Gets the immutable values and events a designer may author on a label.</summary>
    public static new DesignTable<Label> DesignInfo { get; } = DesignTable.Extend<Label>(Control.DesignInfo, static () => new Label())
        .Value(nameof(Text), static label => label.Text, static (label, value) => label.Text = value,
            static (Label label, out string value) => (value = label.Text).Length != 0,
            static label => label.Text = "", CodeWriters.StringLiteral)
        .Value(nameof(HorizontalTextAlignment), static label => label.HorizontalTextAlignment,
            static (label, value) => label.HorizontalTextAlignment = value,
            static (Label label, out Alignment value) => (value = label.HorizontalTextAlignment) != Alignment.Start,
            static label => label.HorizontalTextAlignment = Alignment.Start, static (_, value) => $"global::SoloUI.Alignment.{value}")
        .Value(nameof(VerticalTextAlignment), static label => label.VerticalTextAlignment,
            static (label, value) => label.VerticalTextAlignment = value,
            static (Label label, out Alignment value) => (value = label.VerticalTextAlignment) != label.DefaultVerticalTextAlignment,
            static label => label.VerticalTextAlignment = label.DefaultVerticalTextAlignment,
            static (_, value) => $"global::SoloUI.Alignment.{value}")
        .Value(nameof(Wrapping), static label => label.Wrapping, static (label, value) => label.Wrapping = value,
            static (Label label, out TextWrapping value) => (value = label.Wrapping) != TextWrapping.NoWrap,
            static label => label.Wrapping = TextWrapping.NoWrap, static (_, value) => $"global::SoloUI.Text.TextWrapping.{value}")
        .Value(nameof(Trimming), static label => label.Trimming, static (label, value) => label.Trimming = value,
            static (Label label, out TextTrimming value) => (value = label.Trimming) != label.DefaultTrimming,
            static label => label.Trimming = label.DefaultTrimming, static (_, value) => $"global::SoloUI.Text.TextTrimming.{value}")
        .CodeOnly(nameof(TextSelectable), "The design property SelectionBoundary represents all selection modes.")
        .Event<EventArgs>(nameof(TextChanged), static (label, handler) => label.TextChanged += handler,
            static (label, handler) => label.TextChanged -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty label.</summary>
    public Label() : this(new TextDocument())
    {
    }

    /// <summary>Creates an independent presentation of a document that may be shared with other views.</summary>
    /// <param name="document">The content source. Changing the label's Text edits the supplied document.</param>
    public Label(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _text = new(document);
        _textChanged = new(this, DeliverTextChanged);
        Composition.Add(_text, CompositionLayer.Content);
        Composition.Add(_selection, CompositionLayer.Content);
        Composition.BindChangeNotification(document, _textChanged);
    }

    /// <summary>Occurs after the committed text changes.</summary>
    public event UIHandler<EventArgs> TextChanged
    {
        add => _textChanged.Add(value);
        remove => _textChanged.Remove(value);
    }

    /// <summary>Gets or sets the current text. Empty by default.</summary>
    public string Text
    {
        get => _document.GetText();
        set
        {
            VerifyPartOwnerAccess();
            ArgumentNullException.ThrowIfNull(value);
            _document.SetText(value);
        }
    }

    /// <summary>Gets or sets horizontal text alignment. Start by default.</summary>
    public Alignment HorizontalTextAlignment
    {
        get => _text.HorizontalAlignment;
        set
        {
            var previous = _text.HorizontalAlignment;
            _text.HorizontalAlignment = value;
            if (previous != value) { NotifyTextLayoutChanged(nameof(HorizontalTextAlignment)); }
        }
    }

    /// <summary>Gets or sets vertical text alignment. Start by default.</summary>
    public Alignment VerticalTextAlignment
    {
        get => _text.VerticalAlignment;
        set
        {
            var previous = _text.VerticalAlignment;
            _text.VerticalAlignment = value;
            if (previous != value) { NotifyTextLayoutChanged(nameof(VerticalTextAlignment)); }
        }
    }

    /// <summary>Gets or sets whether text wraps at the available inner width. NoWrap by default.</summary>
    public TextWrapping Wrapping
    {
        get => _text.Wrapping;
        set
        {
            var previous = _text.Wrapping;
            _text.Wrapping = value;
            if (previous != value) { NotifyTextLayoutChanged(nameof(Wrapping)); }
        }
    }

    /// <summary>Gets or sets trimming at the available inner width. None by default.</summary>
    public TextTrimming Trimming
    {
        get => _text.Trimming;
        set
        {
            var previous = _text.Trimming;
            _text.Trimming = value;
            if (previous != value) { NotifyTextLayoutChanged(nameof(Trimming)); }
        }
    }

    private void NotifyTextLayoutChanged(string member) => Window?.ActiveDesignSurface?.LabelTextLayoutChanged?.Invoke(this, member);

    /// <summary>Gets or sets whether this text participates in selection.</summary>
    /// <remarks>Setting true joins the enclosing scope. Use the selection boundary to make a narrower scope.</remarks>
    public bool TextSelectable
    {
        get => SelectionBoundary != TextSelectionBoundary.Disabled;
        set => SelectionBoundary = value ? TextSelectionBoundary.Unrestricted : TextSelectionBoundary.Disabled;
    }

    /// <summary>Handles a text change before the public event handlers.</summary>
    /// <param name="e">Empty event arguments.</param>
    /// <returns>A task completing when handling finishes.</returns>
    protected virtual ValueTask OnTextChanged(EventArgs e) => default;

    /// <summary>Uses zero horizontal padding and the theme spacing unit vertically when Padding is unset.</summary>
    /// <param name="metrics">The effective theme metrics.</param>
    /// <returns>The default space around the text.</returns>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(0, metrics.SpacingUnit);

    /// <summary>Uses the I-beam when the pointer is over participating text.</summary>
    protected override Cursor? CursorAt(PointF localPoint)
        => Cursor ?? (Surface is { } surface && surface.TextSelection.Order.Contains(_text.SelectionMember)
            && _text.ContainsTextAt(localPoint) ? Input.Cursor.IBeam : null);

    private ValueTask DeliverTextChanged(object sender, EventArgs args) => OnTextChanged(args);

    internal override TouchGestures DirectTouchGestures => base.DirectTouchGestures |
        (TextSelectable ? TouchGestures.Hold : TouchGestures.None);

    internal override TouchGestures TouchGesturesAt(PointF local) => _text.ContainsTextAt(local)
        ? DirectTouchGestures : DirectTouchGestures & ~TouchGestures.Hold;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture is not { Kind: TouchGestures.Hold, Phase: TouchGesturePhase.Started } ||
            !TextSelectable || ContextMenuEntry is not null || Surface is not { } surface) { return; }
        var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
        var member = _text.SelectionMember;
        surface.TextSelection.RebuildOrder(surface.Root);
        if (!surface.TextSelection.Order.Contains(member) || !_text.TryHit(point, out var hit) ||
            !Focus() || !surface.TextSelection.Order.Contains(member)) { return; }
        var (start, length) = member.WordAt(hit.Index, hit.Affinity);
        surface.TextSelection.Set(new(member, start, TextAffinity.Backward), new(member, start + length, TextAffinity.Forward));
    }

    internal virtual Alignment DefaultVerticalTextAlignment => Alignment.Start;
    internal virtual TextTrimming DefaultTrimming => TextTrimming.None;
}
