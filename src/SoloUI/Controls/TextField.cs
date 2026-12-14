using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using TextPart = SoloUI.Visuals.Text;
using Font = SoloUI.Text.Font;

namespace SoloUI.Controls;

/// <summary>Shared text entry, document, selection, field styling and viewport for editable controls.</summary>
public abstract partial class TextField : Control
{
    private readonly Edit _edit;
    private readonly TextDocument _hint = new();
    private readonly TextDocument _error = new();
    private readonly FieldText _entry;
    private readonly Decoration _placeholder;
    private readonly Decoration _errorMessage;
    private readonly Scroll _scroll;
    private readonly ScrollBar? _verticalBar;
    private readonly ScrollBar? _horizontalBar;
    private readonly UITimer _blink;
    private readonly ValueChangeEvent<EventArgs> _textChanged;
    private RectangleF _fieldBounds;
    private RectangleF _textBounds;
    private RectangleF _errorBounds;
    private PointF? _dropPreview;
    private int? _visibleCharacters;
    private bool _declaredText;
    private bool _declaredHint;
    private bool _declaredError;
    private bool? _readOnly;
    private bool _caretVisible = true;
    private bool _keepCaretInView = true;
    private bool _arranging;
    private long _caretActivity;
    internal long PlaceholderRevision { get; private set; }
    internal long ErrorTextRevision { get; private set; }
    internal long ReadOnlyRevision { get; private set; }
    internal long VisibleCharactersRevision { get; private set; }

    /// <summary>Creates a field over the supplied document.</summary>
    protected TextField(TextDocument document, bool multiline)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        _entry = new(this, document)
        {
            Scrollable = true,
            VerticalAlignment = multiline ? Alignment.Start : Alignment.Center,
            Wrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        _placeholder = new(this, _hint, error: false)
        {
            IsSelectionContent = false,
            VerticalAlignment = multiline ? Alignment.Start : Alignment.Center,
        };
        _errorMessage = new(this, _error, error: true) { IsSelectionContent = false, Wrapping = TextWrapping.Wrap };
        _edit = new(_entry, multiline)
        {
            CaretChanged = CaretChanged,
            InputContextChanged = SetCaretLifetime,
            CompositionStarted = RetireTouchSelection,
        };
        if (multiline)
        {
            _verticalBar = new ScrollBar { Orientation = Orientation.Vertical, Visible = false };
            _horizontalBar = new ScrollBar { Orientation = Orientation.Horizontal, Visible = false };
            AddPart(_verticalBar, above: true);
            AddPart(_horizontalBar, above: true);
        }

        _scroll = new(_horizontalBar, _verticalBar, OffsetChanged);
        _blink = new(this) { Interval = TimeSpan.FromMilliseconds(530) };
        _blink.Tick += BlinkCaret;
        _textChanged = new(this, DeliverTextChanged);
        Composition.Add(new Background(this), CompositionLayer.Background);
        Composition.Add(_entry, CompositionLayer.Content);
        Composition.Add(_placeholder, CompositionLayer.Content);
        Composition.Add(_errorMessage, CompositionLayer.Content);
        Composition.Add(_scroll, CompositionLayer.Content);
        Composition.Add(_edit, CompositionLayer.Content);
        Composition.Add(_edit.TextInput, CompositionLayer.Content);
        Composition.Add(new Caret(this), CompositionLayer.Overlay);
        Composition.BindChangeNotification(document, _textChanged);
    }

    /// <summary>Gets the common editor properties and event descriptions.</summary>
    public static new DesignTable<TextField> DesignInfo { get; } = DesignTable.Extend<TextField>(Control.DesignInfo, factory: null)
        .Value(nameof(Text), static field => field.Text, static (field, value) => field.Text = value,
            static (TextField field, out string value) => field.ReadText(out value),
            static field => field.ResetText(), CodeWriters.StringLiteral)
        .Value(nameof(Placeholder), static field => field.Placeholder, static (field, value) => field.Placeholder = value,
            static (TextField field, out string value) => field.ReadHint(out value),
            static field => field.ResetHint(), CodeWriters.StringLiteral)
        .Value(nameof(ErrorText), static field => field.ErrorText, static (field, value) => field.ErrorText = value,
            static (TextField field, out string value) => field.ReadError(out value),
            static field => field.ResetError(), CodeWriters.StringLiteral)
        .Value(nameof(ReadOnly), static field => field.ReadOnly, static (field, value) => field.ReadOnly = value,
            static (TextField field, out bool value) => field.ReadReadOnly(out value),
            static field => field.ResetReadOnly(), CodeWriters.Boolean)
        .Value(nameof(VisibleCharacters), static field => field.VisibleCharacters, static (field, value) => field.VisibleCharacters = value,
            static (TextField field, out int value) => field.ReadVisibleCharacters(out value),
            static field => field.ResetVisibleCharacters(), CodeWriters.WholeNumber)
        .Event<EventArgs>(nameof(TextChanged), static (field, handler) => field.TextChanged += handler,
            static (field, handler) => field.TextChanged -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets the one committed source, which can also be shared with another view.</summary>
    public TextDocument Document { get; }

    /// <summary>Gets or sets the committed text.</summary>
    public string Text
    {
        get => Document.GetText();
        set => Assign(Document, ref _declaredText, value);
    }

    /// <summary>Gets or sets the hint displayed while the field is empty.</summary>
    public string Placeholder
    {
        get => _hint.GetText();
        set => AssignDecoration(error: false, value, hasDeclaration: true);
    }

    /// <summary>Gets or sets the validation message displayed below the field.</summary>
    public string ErrorText
    {
        get => _error.GetText();
        set => AssignDecoration(error: true, value, hasDeclaration: true);
    }

    /// <summary>Gets or sets whether user editing is disabled.</summary>
    public bool ReadOnly { get => _edit.ReadOnly; set => SetReadOnly(value); }

    /// <summary>Re-enables ordinary text entry and clears the read-only declaration.</summary>
    public void ResetReadOnly() => SetReadOnly(null);

    /// <summary>Gets or sets the number of typical characters in the field's natural width.</summary>
    public int VisibleCharacters
    {
        get => _visibleCharacters ?? 20;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            SetVisibleCharacters(value);
        }
    }

    /// <summary>Restores the default number of visible characters used for measurement.</summary>
    public void ResetVisibleCharacters() => SetVisibleCharacters(null);

    /// <summary>Occurs after a committed change reaches the document and its views.</summary>
    public event UIHandler<EventArgs>? TextChanged
    {
        add => _textChanged.Add(value);
        remove => _textChanged.Remove(value);
    }

    /// <summary>Handles the committed change before public subscribers.</summary>
    protected virtual ValueTask OnTextChanged(EventArgs e) => default;

    /// <inheritdoc/>
    protected override bool DefaultFocusable => true;

    /// <inheritdoc/>
    protected override bool DefaultTabStop => true;

    /// <inheritdoc/>
    protected override TextSelectionBoundary DefaultSelectionBoundary => TextSelectionBoundary.ControlOnly;

    /// <inheritdoc/>
    protected override Color DefaultBackColor(Theme theme) => theme.Background;

    /// <inheritdoc/>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.FieldPadding, 0);

    /// <inheritdoc/>
    protected internal override bool PaintsOwnFocusIndicator => !EffectiveTheme.Metrics.RoundedOuterFocus;

    internal Edit Editing => _edit;
    internal TextPart Entry => _entry;
    internal PointF TextOffset => _scroll.Rendered;
    internal RectangleF EntryBounds => _textBounds;
    internal RectangleF FieldBounds => _fieldBounds;
    private bool IsStandardTextEditor => GetType() == typeof(TextBox) || GetType() == typeof(TextArea);

    internal bool CanOfferTextDrag => IsStandardTextEditor && !_edit.Password && _entry.Projection is not { HasPreedit: true };

    internal bool CanReceiveTextDrop => IsStandardTextEditor
        && AllowsStockDrop && CanHoldFocus && !ReadOnly && !_edit.Password;
    internal virtual float FieldHeight => EffectiveTheme.Metrics.ControlHeight;
    internal virtual float LeadingInset => 0;
    internal virtual float TrailingInset => 0;

    internal bool TryHitTextDrop(PointF point, out TextHitTest hit)
    {
        hit = default;
        PointF origin = WindowOrigin;
        PointF local = new(point.X - origin.X, point.Y - origin.Y);
        return CanReceiveTextDrop && _textBounds.Contains(local) &&
            (Document.Length == 0 && _entry.Projection is not { HasPreedit: true } ||
                _entry.TryHit(local, out hit, clamp: true));
    }

    internal void SetTextDropPreview(PointF? point)
    {
        if (_dropPreview == point) { return; }
        _dropPreview = point;
        Invalidate(Affects.Paint);
    }

    internal void SetTextStyles(IEnumerable<TextStyleRange> ranges)
    {
        VerifyMutable();
        _entry.SetStyles(ranges);
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint)
    {
        if (Cursor is { } declared) { return declared; }
        if (IsFieldCommand || !_fieldBounds.Contains(localPoint) || Surface is not { } surface
            || !surface.TextSelection.Order.Contains(_entry.SelectionMember)) { return null; }

        // A command on the hit path inherits ordinary declarations instead of the field's entry hint.
        if (Children.Length != 0)
        {
            var origin = WindowOrigin;
            var point = new PointF(origin.X + localPoint.X, origin.Y + localPoint.Y);
            if (surface.Router.HitTestWithin(this, point) is FieldIcon { IsCommand: true }) { return null; }
        }

        return Cursor.IBeam;
    }

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available)
    {
        var padding = Padding;
        ThemeMetrics metrics = EffectiveTheme.Metrics;
        float unit = Surface is { TextRenderer: not null }
            ? MeasureText("0", new SizeF(float.PositiveInfinity, float.PositiveInfinity)).Width : Font.Size * 0.6f;
        float width = Math.Min(available.Width, (unit * VisibleCharacters) + padding.Horizontal + LeadingInset + TrailingInset);
        if (_error.Length == 0) { return new(width, FieldHeight); }
        float message = _errorMessage.MeasureDisplayed(width).Height;
        return new(width, (float)Math.Min(float.MaxValue, (double)FieldHeight + metrics.SpacingUnit + message));
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (_edit.Multiline) { _scroll.ConsumeWheel(e, EffectiveTheme.Metrics.RowHeight, true, true); }
        return default;
    }

    private ValueTask DeliverTextChanged(object sender, EventArgs args) => OnTextChanged(args);

    private void Assign(TextDocument document, ref bool declared, string value, bool hasDeclaration = true)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(value);
        declared = hasDeclaration;
        document.Replace(0, document.Length, value);
    }

    private bool ReadText(out string value) { value = Text; return _declaredText; }
    private bool ReadHint(out string value) { value = Placeholder; return _declaredHint; }
    private bool ReadError(out string value) { value = ErrorText; return _declaredError; }
    private bool ReadVisibleCharacters(out int value) { value = VisibleCharacters; return _visibleCharacters.HasValue; }
    private bool ReadReadOnly(out bool value) { value = _readOnly.GetValueOrDefault(); return _readOnly.HasValue; }
    private void ResetText() => Assign(Document, ref _declaredText, "", hasDeclaration: false);
    private void ResetHint() => AssignDecoration(error: false, "", hasDeclaration: false);
    private void ResetError() => AssignDecoration(error: true, "", hasDeclaration: false);

    private void AssignDecoration(bool error, string value, bool hasDeclaration)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(value);
        var document = error ? _error : _hint;
        ref bool declared = ref (error ? ref _declaredError : ref _declaredHint);
        long previous = document.Revision;
        bool declarationChanged = declared != hasDeclaration;
        declared = hasDeclaration;
        document.Replace(0, document.Length, value);
        if (declarationChanged || previous != document.Revision)
        {
            if (error) { ErrorTextRevision++; }
            else { PlaceholderRevision++; }
            NotifyDesignFieldChanged(error ? nameof(ErrorText) : nameof(Placeholder));
        }
    }

    private void SetVisibleCharacters(int? value)
    {
        VerifyMutable();
        if (_visibleCharacters == value) { return; }
        _visibleCharacters = value;
        VisibleCharactersRevision++;
        Invalidate(Affects.Measure);
        NotifyDesignFieldChanged(nameof(VisibleCharacters));
    }

    internal void NotifyDesignFieldChanged(string member) => Window?.ActiveDesignSurface?.TextFieldChanged?.Invoke(this, member);

    private void SetReadOnly(bool? value)
    {
        VerifyMutable();
        bool wasReadOnly = _edit.ReadOnly;
        bool declarationChanged = _readOnly != value;
        if (declarationChanged) { ReadOnlyRevision++; }
        _readOnly = value;
        RefreshReadOnly();
        if (wasReadOnly != _edit.ReadOnly) { NotifyDesignDropCapabilityChanged(); }
        else if (declarationChanged) { NotifyDesignFieldChanged(nameof(ReadOnly)); }
    }

    private protected virtual bool IsFieldCommand => false;

    private protected void RefreshReadOnly() => _edit.ReadOnly = IsFieldCommand || _readOnly == true;

    private void CaretChanged()
    {
        _caretVisible = true;
        if (Application.Current is { } application) { _caretActivity = application.Timestamp; }
        if (!_arranging) { RevealCaret(); }
        _keepCaretInView = true;
        Invalidate(Affects.Paint);
    }

    private void RevealCaret()
    {
        if (!HasKeyboardFocus || !_scroll.HasGeometry || _textBounds.IsEmpty) { return; }
        RectangleF caret = _edit.CaretBounds;
        if (caret.Height == 0) { return; }
        PointF offset = _scroll.Rendered;
        float x = caret.Left < _textBounds.Left ? caret.Left - _textBounds.Left : Math.Max(0, caret.Right - _textBounds.Right);
        float y = caret.Top < _textBounds.Top ? caret.Top - _textBounds.Top : Math.Max(0, caret.Bottom - _textBounds.Bottom);
        if (_arranging) { _scroll.SetDuringLayout(offset.X + x, offset.Y + y); }
        else { _scroll.Reveal(offset.X + x, offset.Y + y); }
    }

    private void OffsetChanged(Point? displacement, bool layout)
    {
        // A deliberate scroll keeps the chosen viewport through layout until the caret moves or the document changes.
        if (!layout) { _keepCaretInView = false; }
        _entry.ScrollOffset = _scroll.Rendered;
        if (!_arranging) { _edit.RelocateNativeCaret(); }
        Invalidate(!_arranging && _edit.Multiline && Document.HasHardBreaks ? Affects.Measure | Affects.Paint : Affects.Paint);
    }

    private void SetCaretLifetime(bool active)
    {
        _caretVisible = true;
        if (IsFieldCommand)
        {
            _blink.Stop();
            return;
        }
        if (active && Application.Current is { } application)
        {
            _caretActivity = application.Timestamp;
            _blink.Start();
        }
        else if (!HasKeyboardFocus) { _blink.Stop(); }
        Invalidate(Affects.Paint);
    }

    private ValueTask BlinkCaret(object sender, EventArgs e)
    {
        if (HasKeyboardFocus && Application.Current is { } application)
        {
            var elapsed = application.Timestamp - _caretActivity;
            bool visible = elapsed < _blink.Interval.TotalSeconds * application.Time.TimestampFrequency || !_caretVisible;
            if (visible != _caretVisible)
            {
                _caretVisible = visible;
                Invalidate(Affects.Paint);
            }
        }
        else { _blink.Stop(); }
        return default;
    }

    private void PaintFieldBackground(in PaintContext context, RectangleF bounds) =>
        PrepareFieldFrame(context, bounds).Paint(context.Canvas);

    private FieldFrame PrepareFieldFrame(in PaintContext context, RectangleF bounds)
    {
        var theme = context.Theme;
        Color border = _error.Length != 0 ? theme.Destructive
            : HasKeyboardFocus && !theme.Metrics.RoundedOuterFocus ? theme.Ring : theme.Input;
        return new(bounds, theme.Metrics.CornerRadius, BackColor, context.StateColor(border), theme.Metrics.BorderWidth);
    }

    private readonly record struct FieldFrame(RectangleF Bounds, float Radius, Color Fill, Color Border, float Width)
    {
        internal void Paint(Drawing.Canvas canvas)
        {
            canvas.FillRoundedRectangle(Bounds, Radius, Fill);
            canvas.DrawRoundedRectangle(Bounds, Radius, Border, Width);
        }
    }

    private sealed class Background(TextField owner) : VisualPart(typeof(Background))
    {
        internal TextField Field => owner;
        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context) => owner.PaintFieldBackground(context, owner._fieldBounds);
    }

    private sealed class Caret(TextField owner) : VisualPart(typeof(Caret))
    {
        internal TextField Field => owner;
        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            var mark = owner.PrepareCaret(context.Theme);
            var range = owner.TouchRange;
            if (mark.Ink.IsEmpty && range is null) { return; }
            using var clip = context.Canvas.Clip(owner._textBounds);
            mark.Paint(context.Canvas);
            if (range is { } handles)
            {
                context.Canvas.FillRectangle(owner.TouchHandle(handles.Anchor), context.Theme.Ring);
                context.Canvas.FillRectangle(owner.TouchHandle(handles.Active), context.Theme.Ring);
            }
        }
    }

    private Visuals.RectangleFill PrepareCaret(Theme theme)
    {
        if (_dropPreview is { } point && TryHitTextDrop(point, out var hit))
        {
            return new(_entry.CaretBounds(hit.Index, hit.Affinity), theme.Ring);
        }
        return _caretVisible && HasKeyboardFocus && !IsFieldCommand ? new(_edit.CaretBounds, ForeColor) : default;
    }

    private sealed class FieldText(TextField field, TextDocument source) : TextPart(source, typeof(FieldText))
    {
        private TextStyles? _styles;
        private protected override TextStyles? Styles => _styles;
        internal bool HasStyles => _styles is not null;

        internal void SetStyles(IEnumerable<TextStyleRange> ranges)
        {
            _styles = new(ranges, source.Length);
            field.Invalidate(Affects.Measure | Affects.Paint);
        }

        public override void Arrange(RectangleF bounds) => base.Arrange(field._textBounds);
    }

    private sealed class Decoration(TextField field, TextDocument source, bool error)
        : TextPart(source, typeof(Decoration))
    {
        private protected override Font FontFor(Control owner, Theme theme, Font effective)
            => error ? owner.ResolveFont(theme.SmallFont) : effective;

        private protected override Color ForegroundFor(Control owner, Theme theme) => error ? theme.Destructive : theme.MutedForeground;

        public override void Arrange(RectangleF bounds) => base.Arrange(error ? field._errorBounds : field._textBounds);

        public override void Paint(in PaintContext context)
        {
            if (error || field.Document.Length == 0 && field._entry.Projection is not { HasPreedit: true })
            {
                base.Paint(context);
            }
            else
            {
                ReleasePreparation();
            }
        }
    }
}
