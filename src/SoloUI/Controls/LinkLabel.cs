using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI.Controls;

/// <summary>A text link that raises the shared <see cref="ButtonBase.Click"/> event for an application action.</summary>
public sealed partial class LinkLabel : ButtonBase
{
    private readonly TextDocument _document = new();
    private readonly TextPart _caption;
    private bool? _showNewWindowIndicator;
    private bool _textDeclared;
    private long _textRevision;
    private Uri? _linkUri;

    /// <summary>Creates an empty text link with the standard pointer and keyboard activation behavior.</summary>
    public LinkLabel()
    {
        Press.RepeatsEnter = false;
        _caption = new(_document) { IsSelectionContent = false, Underline = true };
        Composition.Add(_caption, CompositionLayer.Content);
    }

    /// <summary>Gets the link caption, indicator and inherited activation authoring declarations.</summary>
    public static new DesignTable<LinkLabel> DesignInfo { get; } =
        DesignTable.Extend<LinkLabel>(ButtonBase.DesignInfo, static () => new LinkLabel())
            .RevisionedValue(nameof(Text), static link => link.Text, static (link, value) => link.Text = value,
                static (LinkLabel link, out string value) => link.ReadText(out value),
                static link => link.AssignText(string.Empty, declared: false), CodeWriters.StringLiteral,
                static link => link._textRevision)
            .Value(nameof(ShowNewWindowIndicator), static link => link.ShowNewWindowIndicator,
                static (link, value) => link.ShowNewWindowIndicator = value,
                static (LinkLabel link, out bool value) => link.ReadIndicator(out value),
                static link => link.AssignIndicator(null), CodeWriters.Boolean)
            .CodeOnly(nameof(LinkUri), "The application supplies the link destination with the exported data.")
            .Build();

    internal static DesignMember CaptionMember { get; } = DesignInfo.Members.Single(member => member.Name == nameof(Text));

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the link text. Empty by default.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string Text
    {
        get => _document.GetText();
        set => AssignText(value, declared: true);
    }

    /// <summary>Gets or sets whether a nonempty caption shows the new-window icon. False by default.</summary>
    /// <remarks>The icon is part of the link's existing action. An enabled caption can wrap to keep the icon beside it.</remarks>
    public bool ShowNewWindowIndicator
    {
        get => _showNewWindowIndicator ?? false;
        set => AssignIndicator(value);
    }

    /// <summary>Gets or sets the optional HTTP or HTTPS destination used when exporting the link.</summary>
    /// <remarks>The application still owns activation through the Click event.</remarks>
    public Uri? LinkUri
    {
        get => _linkUri;
        set
        {
            VerifyMutable();
            if (value is not null && (!value.IsAbsoluteUri || value.Scheme is not ("http" or "https")))
            {
                throw new ArgumentException("A link destination must be an absolute HTTP or HTTPS URI.", nameof(value));
            }
            _linkUri = value;
        }
    }

    private void AssignIndicator(bool? value)
    {
        VerifyMutable();
        if (_showNewWindowIndicator == value) { return; }
        var icon = value == true ? Lucide.Get("external-link") : null;
        _showNewWindowIndicator = value;
        _caption.TrailingIcon = icon;
        _caption.Wrapping = icon is null ? TextWrapping.NoWrap : TextWrapping.Wrap;
    }

    private bool ReadIndicator(out bool value)
    {
        value = ShowNewWindowIndicator;
        return _showNewWindowIndicator.HasValue;
    }

    /// <inheritdoc/>
    protected override Color DefaultForeColor(Theme theme) => theme.LinkTextColor();

    /// <inheritdoc/>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(0, metrics.SpacingUnit);

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint) => Cursor ?? (IsEnabledInTree ? Input.Cursor.Hand : null);

    internal TextPart ResizeCaption => _caption;

    internal void PaintToolboxLink(in PaintContext context, Control destination, RectangleF bounds)
    {
        if (context.Canvas.Text is not { } renderer) { return; }
        using var appearance = new ToolboxAppearanceScope(this, destination);
        using var clip = context.Canvas.ClipAt(bounds);
        var projected = new PaintContext(context.Canvas, context.Damage, destination.EffectiveTheme, VisualState.Default, Font);
        var padding = Padding;
        var content = new RectangleF(new PointF(padding.Left, padding.Top), padding.Inset(bounds.Size));
        _caption.PaintDesignMove(this, projected, renderer, content);
    }

    private void AssignText(string value, bool declared)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(value);
        using (var current = _document.Read())
        {
            if (_textDeclared == declared && current.Span.SequenceEqual(value)) { return; }
        }

        _textDeclared = declared;
        _textRevision++;
        _document.SetText(value);
        Window?.ActiveDesignSurface?.LinkCaptionChanged?.Invoke(this);
    }

    private bool ReadText(out string value) { value = Text; return _textDeclared; }
}
