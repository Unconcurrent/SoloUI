using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI.Controls;

// Design: Button.
// Look: ControlHeight high, ButtonPadding left and right, text 13 regular, an IconSize icon with IconGap before the
//   text; icon only buttons are ControlHeight square. Styles: Primary fill with PrimaryForeground, Secondary with
//   SecondaryForeground, Destructive with DestructiveForeground, Ghost transparent with Foreground. No border.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Feel: Hover, pressed, busy and disabled are the state mixes of the style's fill and text; Ghost hovers to the
//   Background hover mix. Busy while an async Click runs: busy mix, busy cursor, clicks dropped. Focus ring 2 outside.
// Behaviour: Click on release inside, Space activates on release, Enter on press; a press dragged out and released
//   outside does nothing.
/// <summary>A content-sized action button using the shared pointer, keyboard and asynchronous activation behaviour.</summary>
/// <remarks>
/// Space activates on release and Enter immediately. While Click is pending, Press keeps the button Busy and drops
/// further activations unless its BlocksWhileBusy property is false. The framework supplies capture, focus and its ring.
/// </remarks>
public partial class Button : ButtonBase
{
    private readonly TextDocument _document = new();
    private readonly Caption _caption;
    private readonly Face _face;
    private readonly Selection _selection = new();
    private ButtonStyle? _style;
    private Icon? _icon;
    private readonly bool _allowsDesignMoveRoles;
    private bool _textDeclared;
    private bool _iconDeclared;

    /// <summary>Creates an empty Primary button with automatic size and theme-derived padding.</summary>
    public Button() : this(typeof(Button)) { }

    private protected Button(Type exactFaceOwner) : this(exactFaceOwner, null) { }

    internal Button(Type exactFaceOwner, Type? exactDesignMoveOwner)
    {
        _allowsDesignMoveRoles = GetType() == typeof(Button) || GetType() == exactDesignMoveOwner;
        _textChanged = new ValueChangeEvent<EventArgs>(this, (_, args) => OnTextChanged(args));
        _caption = new Caption(this, _document)
        {
            HorizontalAlignment = Alignment.Center,
            VerticalAlignment = Alignment.Center,
        };
        _face = new Face(this, GetType() == exactFaceOwner);
        Composition.Add(_face, CompositionLayer.Background);
        Composition.Add(_caption, CompositionLayer.Content);
        Composition.Add(_selection, CompositionLayer.Content);
        Composition.BindChangeNotification(_document, _textChanged);
    }

    private protected void AlignCaption(Alignment alignment) => _caption.HorizontalAlignment = alignment;

    internal void TrimCaptionAtEnd()
    {
        AlignCaption(Alignment.Start);
        _caption.Trimming = TextTrimming.CharacterEllipsis;
    }

    internal override bool IgnoresOtherHoverState =>
        _face.PaintTranslatesWithOwner && HasButtonComposition;

    internal bool UsesDesignMoveButtonParts => _allowsDesignMoveRoles && Children.IsEmpty && HasButtonComposition;

    private bool HasButtonComposition =>
        CompositionIfAny is { Parts: [var face, var caption, var selection, var notification] }
        && face.Part == _face && face.Layer == CompositionLayer.Background
        && caption.Part == _caption && caption.Layer == CompositionLayer.Content
        && selection.Part == _selection && selection.Layer == CompositionLayer.Content
        && notification.Part is not VisualPart;

    /// <summary>Gets the caption, icon, style and event authoring declarations.</summary>
    public static new DesignTable<Button> DesignInfo { get; } =
        DesignTable.Extend<Button>(ButtonBase.DesignInfo, static () => new Button())
            .Value(nameof(Text), static button => button.Text, static (button, value) => button.Text = value,
                static (Button button, out string value) => button.ReadText(out value),
                static button => button.AssignText(string.Empty, declared: false), CodeWriters.StringLiteral)
            .Value(nameof(Style), static button => button.Style, static (button, value) => button.Style = value,
                static (Button button, out ButtonStyle value) => button.ReadStyle(out value),
                static button => button.AssignStyle(null), static (_, value) => $"global::SoloUI.Controls.ButtonStyle.{value}")
            .Value(nameof(Icon), static button => button.Icon, static (button, value) => button.Icon = value,
                static (Button button, out Icon? value) => button.ReadIcon(out value),
                static button => button.AssignIcon(null, declared: false), CodeWriters.WriteIcon)
            .CodeOnly(nameof(TextSelectable), "SelectionBoundary represents all selection modes.")
            .Event<EventArgs>(nameof(TextChanged), static (button, handler) => button.TextChanged += handler,
                static (button, handler) => button.TextChanged -= handler, isDefault: false)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the centered, unwrapped caption; empty by default.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string Text
    {
        get => _document.GetText();
        set => AssignText(value, declared: true);
    }

    /// <summary>Gets or sets the optional icon displayed before the text.</summary>
    public Icon? Icon { get => _icon; set => AssignIcon(value, declared: true); }

    /// <summary>Gets or sets whether the caption participates in text selection.</summary>
    public bool TextSelectable
    {
        get => SelectionBoundary != TextSelectionBoundary.Disabled;
        set => SelectionBoundary = value ? TextSelectionBoundary.ControlOnly : TextSelectionBoundary.Disabled;
    }

    /// <inheritdoc/>
    protected override TextSelectionBoundary DefaultSelectionBoundary => TextSelectionBoundary.Disabled;

    /// <summary>Gets the style used when the application has supplied no style request.</summary>
    protected virtual ButtonStyle DefaultStyle => ButtonStyle.Primary;

    /// <summary>Gets or sets the paired background and foreground roles; Primary by default.</summary>
    /// <remarks>Explicit ForeColor and BackColor values still take precedence over the selected roles.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined style.</exception>
    public ButtonStyle Style
    {
        get => _style ?? DefaultStyle;
        set => AssignStyle(value);
    }

    /// <summary>Gets the selected style's foreground when ForeColor is unset.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>The matching foreground role.</returns>
    protected override Color DefaultForeColor(Theme theme) => Style switch
    {
        ButtonStyle.Secondary => theme.SecondaryForeground,
        ButtonStyle.Destructive => theme.DestructiveForeground,
        ButtonStyle.Ghost => theme.Foreground,
        _ => theme.PrimaryForeground,
    };

    /// <summary>Gets the selected style's background when BackColor is unset.</summary>
    /// <param name="theme">The effective theme.</param>
    /// <returns>The matching background role.</returns>
    protected override Color DefaultBackColor(Theme theme) => Style switch
    {
        ButtonStyle.Secondary => theme.Secondary,
        ButtonStyle.Destructive => theme.Destructive,
        ButtonStyle.Ghost => Color.Transparent,
        _ => theme.Primary,
    };

    /// <summary>Uses the theme's button inset horizontally and one spacing unit vertically.</summary>
    /// <param name="metrics">The effective theme metrics.</param>
    /// <returns>The default content padding.</returns>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.ButtonPadding, metrics.SpacingUnit);

    /// <summary>Measures the caption with the shared text engine and adds padding and the theme control-height minimum.</summary>
    /// <param name="available">The available size, including padding; either dimension may be unbounded.</param>
    /// <returns>The caption's desired size including padding.</returns>
    protected override SizeF MeasureCore(SizeF available) => MeasureButton(available, null);

    private protected virtual float TrailingContentWidth => 0;

    internal SizeF MeasureButton(SizeF available, TextRenderer? projection)
    {
        var padding = Padding;
        var metrics = EffectiveTheme.Metrics;
        bool iconOnly = _icon is not null && _document.Length == 0;
        float leading = CaptionInset;
        float trailing = TrailingContentWidth;
        var room = new SizeF(MathF.Max(0, available.Width - padding.Horizontal - leading - trailing),
            MathF.Max(0, available.Height - padding.Vertical));
        var text = SizeF.Empty;
        if (_document.Length != 0)
        {
            text = MeasureCaption(room, projection);
        }
        float width = iconOnly ? metrics.ControlHeight : text.Width + padding.Horizontal + leading;
        return new SizeF(width + trailing, MathF.Max(metrics.ControlHeight, text.Height + padding.Vertical));
    }

    private SizeF MeasureCaption(SizeF room, TextRenderer? projection)
    {
        if (projection is not null) { return _caption.MeasureDesignMove(this, projection, room.Width); }
        _caption.Prepare(new(this, EffectiveTheme, Font, Surface?.Scale ?? 1, room, isPainting: false));
        return _caption.Measure(room);
    }

    internal void PaintDesignMove(in PaintContext context, TextRenderer renderer, RectangleF bounds, Alignment? alignment = null)
    {
        var appearance = ResolveAppearance(context);
        PaintFace(context, bounds, appearance);
        var padding = Padding;
        var content = new RectangleF(padding.Left, padding.Top, MathF.Max(0, bounds.Width - padding.Horizontal),
            MathF.Max(0, bounds.Height - padding.Vertical));
        _caption.PaintDesignMove(this, context, renderer, CaptionBounds(content), foreground: appearance.Ink, alignment: alignment);
        PaintArtwork(context, bounds, appearance);
    }

    private RectangleF CaptionBounds(RectangleF bounds)
    {
        float leading = Math.Min(bounds.Width, CaptionInset);
        return new(bounds.X + leading, bounds.Y, MathF.Max(0, bounds.Width - leading - TrailingContentWidth), bounds.Height);
    }

    private float CaptionInset => _icon is null ? 0 : EffectiveTheme.Metrics.IconSize + EffectiveTheme.Metrics.IconGap;

    private protected virtual bool? GhostArtworkHovered => null;

    private Appearance ResolveAppearance(in PaintContext context)
    {
        var theme = context.Theme;
        var background = BackColor;
        var foreground = ForeColor;
        var style = Style;
        if (style == ButtonStyle.Ghost && (context.State is VisualState.Default or VisualState.Hovered) &&
            GhostArtworkHovered is { } hovered)
        {
            return new(background, hovered ? foreground : theme.MutedForeground, Color.Empty, _icon, GlowArtwork: hovered);
        }

        if (style == ButtonStyle.Ghost && background.A == 0 &&
            context.State is VisualState.Hovered or VisualState.Pressed or VisualState.Busy)
        {
            background = theme.Background;
        }

        var fill = context.State switch
        {
            VisualState.Busy when UsesLightActionBusy(theme, style, background, foreground) => theme.LightActionBusyColor(background),
            VisualState.Hovered or VisualState.Pressed when style == ButtonStyle.Primary && !HasLocalColors
                && background == theme.Primary && foreground == theme.PrimaryForeground => theme.PrimaryButtonStateColor(context.State),
            _ => context.StateColor(background),
        };
        var ring = this is ToggleButton { Checked: true } && style != ButtonStyle.Ghost ? theme.Ring : Color.Empty;
        return new(fill, context.StateTextColor(foreground), ring, _icon);
    }

    private static void PaintFace(in PaintContext context, RectangleF bounds, in Appearance appearance)
    {
        var metrics = context.Theme.Metrics;
        context.Canvas.FillRoundedRectangle(bounds, metrics.CornerRadius, appearance.Fill);
        if (!appearance.Ring.IsEmpty)
        {
            context.Canvas.DrawRoundedRectangle(bounds, metrics.CornerRadius, appearance.Ring, metrics.BorderWidth);
        }
    }

    private bool UsesLightActionBusy(Theme theme, ButtonStyle style, Color background, Color foreground)
    {
        if (HasLocalColors || style is not (ButtonStyle.Primary or ButtonStyle.Destructive) ||
            (!ReferenceEquals(theme, Theme.White) && Surface?.Host?.Application.IsSystemLightTheme(theme) != true))
        {
            return false;
        }

        return style == ButtonStyle.Primary
            ? background == theme.Primary && foreground == theme.PrimaryForeground
            : background == theme.Destructive && foreground == theme.DestructiveForeground;
    }

    private void PaintArtwork(in PaintContext context, RectangleF bounds, in Appearance appearance)
    {
        if (appearance.Artwork is { } icon)
        {
            var glyph = ArtworkBounds(bounds, context.Theme.Metrics.IconSize);
            new Visuals.ArtworkMark(icon, glyph, appearance.Ink).Paint(context.Canvas, appearance.GlowArtwork);
        }
    }

    private protected RectangleF ArtworkBounds(RectangleF bounds, float iconSize)
    {
        float width = MathF.Max(0, bounds.Width - TrailingContentWidth);
        float side = Math.Min(iconSize, Math.Min(width, bounds.Height));
        float x = _document.Length == 0 ? (width - side) / 2 : Padding.Left;
        return new(x, (bounds.Height - side) / 2, side, side);
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint) =>
        Cursor ?? (Surface is { } surface && surface.TextSelection.Order.Contains(_caption.SelectionMember)
            && _caption.ContainsTextAt(localPoint) ? Input.Cursor.IBeam : null);

    private void AssignText(string value, bool declared)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(value);
        _textDeclared = declared;
        _document.Replace(0, _document.Length, value);
    }

    private void AssignStyle(ButtonStyle? value)
    {
        VerifyMutable();
        if (value is { } style && !Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        Set(ref _style, value, Affects.Paint | Affects.Inherited);
    }

    private void AssignIcon(Icon? value, bool declared)
    {
        VerifyMutable();
        _iconDeclared = declared;
        Set(ref _icon, value, Affects.Measure | Affects.Paint);
    }

    private bool ReadText(out string value) { value = Text; return _textDeclared; }
    private bool ReadStyle(out ButtonStyle value) { value = Style; return _style.HasValue; }
    private bool ReadIcon(out Icon? value) { value = _icon; return _iconDeclared; }

    private readonly record struct Appearance(Color Fill, Color Ink, Color Ring, Icon? Artwork, bool GlowArtwork = false);

    private sealed class Caption(Button button, TextSource source) : TextPart(source, typeof(Caption))
    {
        public override void Arrange(RectangleF bounds) => base.Arrange(button.CaptionBounds(bounds));

        public override void Paint(in PaintContext context)
        {
            ref readonly var appearance = ref button._face.PreparedAppearance;
            PaintText(context, appearance.Ink);
            button.PaintArtwork(context, button.LocalBounds, appearance);
        }
    }

    private sealed class Face(Button button, bool translates) : VisualPart(translates ? typeof(Face) : typeof(VisualPart))
    {
        private Appearance _appearance;

        internal ref readonly Appearance PreparedAppearance => ref _appearance;

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            // Background precedes Caption on each ordinary traversal. Projection resolves a separate appearance.
            _appearance = button.ResolveAppearance(context);
            PaintFace(context, button.LocalBounds, _appearance);
        }
    }
}
