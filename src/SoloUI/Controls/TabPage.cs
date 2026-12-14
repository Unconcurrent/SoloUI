using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

/// <summary>One page of a <see cref="TabView"/>: the tab's text and one content control (section 22).</summary>
/// <remarks>Only the selected page of its view is shown; the others are hidden and keep their state.</remarks>
public class TabPage : Control
{
    internal override bool HasInvariantHoverPaint => GetType() == typeof(TabPage) && !HasVisualComposition;

    private readonly ContentSlot<Control> _slot;
    private string _text = string.Empty;
    private bool _canClose;
    private Icon? _icon;
    private readonly ValueChangeEvent<EventArgs> _textChanged;

    /// <summary>Creates a page with an empty tab and no content.</summary>
    public TabPage()
    {
        _slot = new ContentSlot<Control>(this);
        _textChanged = new(this, DeliverTextChanged);
    }

    /// <summary>Occurs after <see cref="Text"/> changed, by code; not for a value equal to the current one.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the page was disposed.</exception>
    public event UIHandler<EventArgs>? TextChanged
    {
        add => _textChanged.Add(value);
        remove => _textChanged.Remove(value);
    }

    /// <summary>Gets or sets the text of the page's tab. Empty by default.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public string Text
    {
        get => _text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (Set(ref _text, value, Affects.Paint))
            {
                DesignCaptionRevision++;
                (Parent as TabView)?.PageMetadataChanged();
                _textChanged.Raise(EventArgs.Empty);
            }
        }
    }

    private string? _headerText;

    internal string HeaderText => _headerText ?? Text;

    internal void SetHeaderText(string? text)
    {
        if (Set(ref _headerText, text, Affects.Paint)) { (Parent as TabView)?.PageMetadataChanged(); }
    }

    internal int DesignCaptionRevision { get; private set; }

    /// <summary>Gets or sets whether the tab shows a close button and closes on a middle click. False by default.</summary>
    public bool CanClose
    {
        get => _canClose;
        set
        {
            if (Set(ref _canClose, value, Affects.Paint))
            {
                DesignCanCloseRevision++;
                (Parent as TabView)?.PageMetadataChanged();
                Window?.ActiveDesignSurface?.TabCloseFlagChanged?.Invoke(this);
            }
        }
    }

    internal int DesignCanCloseRevision { get; private set; }

    /// <summary>Gets or sets optional immutable artwork drawn before the tab's caption.</summary>
    public Icon? Icon
    {
        get => _icon;
        set
        {
            if (Set(ref _icon, value, Affects.Paint, ReferenceEqualityComparer.Instance))
            {
                (Parent as TabView)?.PageMetadataChanged();
            }
        }
    }

    private bool _headerWarning;

    internal bool HeaderWarning
    {
        get => _headerWarning;
        set
        {
            if (Set(ref _headerWarning, value, Affects.None) && Parent is TabView owner)
            {
                owner.PageHeaderPaintChanged();
            }
        }
    }

    private bool _headerWarningDimmed;

    internal bool HeaderWarningDimmed
    {
        get => _headerWarningDimmed;
        set
        {
            if (Set(ref _headerWarningDimmed, value, Affects.None) && Parent is TabView owner)
            {
                owner.PageHeaderPaintChanged();
            }
        }
    }

    private float? _headerProgress;

    internal float? HeaderProgress
    {
        get => _headerProgress;
        set
        {
            if (Set(ref _headerProgress, value, Affects.None) && Parent is TabView owner)
            {
                owner.PageHeaderPaintChanged();
            }
        }
    }

    /// <summary>Gets or sets the page's content, which fills it, or null for none.</summary>
    /// <exception cref="InvalidOperationException">Set to a control that already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The page or the control is disposed.</exception>
    public Control? Content
    {
        get => _slot.Content;
        set
        {
            VerifyMutable();
            _slot.Set(value);
        }
    }


    /// <summary>Gets the design declarations for this control's content.</summary>
    public static new DesignTable<TabPage> DesignInfo { get; } = DesignTable.Extend<TabPage>(
            Control.DesignInfo, static () => new TabPage())
        .Slot(nameof(Content), static control => control.Content, static (control, value) => control.Content = value)
        .Value(nameof(Text), static page => page.Text, static (page, value) => page.Text = value,
            static (TabPage page, out string value) => (value = page._text).Length != 0,
            static page => page.Text = string.Empty, CodeWriters.StringLiteral)
        .Value(nameof(CanClose), static page => page.CanClose, static (page, value) => page.CanClose = value,
            static (TabPage page, out bool value) => value = page._canClose,
            static page => page.CanClose = false, CodeWriters.Boolean)
        .Reference(nameof(Icon), static page => page.Icon, static (page, value) => page.Icon = value)
        .Event<EventArgs>(nameof(TextChanged), static (page, handler) => page.TextChanged += handler,
            static (page, handler) => page.TextChanged -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Runs when <see cref="Text"/> changed, before the <see cref="TextChanged"/> handlers.</summary>
    /// <param name="e">Empty arguments.</param>
    /// <returns>A task the framework observes; the setter does not wait for it.</returns>
    protected virtual ValueTask OnTextChanged(EventArgs e) => default;

    /// <summary>Lays the content out to fill the page inside its padding.</summary>
    /// <param name="available">The room offered.</param>
    /// <returns>The content's desired size plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available) =>
        Padding.Outset(Content?.Measure(Padding.Inset(available)) ?? SizeF.Empty);

    internal override bool HasWidthDependentHeight => Content is { Visible: true, HasWidthDependentAutoHeight: true };

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        HeightForPageWidth(width, measuredHeight, SettledAlignedHeight);

    internal float HeightForPageWidth(float width, float measuredHeight, ReadAlignedHeight aligned)
    {
        if (Content is not { Visible: true } child) { return measuredHeight; }
        var slot = ContentSlot(new SizeF(width, 0));
        float height = aligned(child, slot.X, slot.Width, Alignment.Stretch);
        return ProjectedDesiredSize(Padding.Outset(new SizeF(slot.Width, height))).Height;
    }

    /// <summary>Places the content inside the padding, stretched.</summary>
    /// <param name="size">The page's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        Content?.ArrangeAligned(ContentSlot(size), Alignment.Stretch, Alignment.Stretch);
    }

    internal RectangleF ContentSlot(SizeF size)
    {
        var padding = Padding;
        return new(new PointF(padding.Left, padding.Top), padding.Inset(size));
    }

    private ValueTask DeliverTextChanged(object sender, EventArgs e) => OnTextChanged(e);
}
