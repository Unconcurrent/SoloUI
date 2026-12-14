// Design: TextArea.
// Look: TextBox border and states, padding 6 by 10, wrapping or horizontal scrolling as set, ScrollBar when it
//   overflows. Optional gutter: Card fill, 1 px Border line at its end, line numbers right-aligned in tabular
//   MutedForeground with 6 by 8 padding, using the text's font. Coloured ranges change only text colour.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Feel: TextBox caret, selection and states; the gutter is not selectable and does not scroll horizontally.

using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>Edits a multiline document with optional wrapping, line numbers and coloured ranges.</summary>
public class TextArea : TextField, ICellEditor<string>
{
    private readonly Gutter _gutter;
    private int? _visibleLines;
    internal const int DefaultVisibleLines = 4;
    private bool? _wrap;
    private bool? _lineNumbers;
    internal long DesignWordWrapRevision { get; private set; }
    internal long DesignLineNumbersRevision { get; private set; }
    internal long DesignVisibleLinesRevision { get; private set; }
    private StringFieldDraft _draft;

    /// <summary>Creates an empty multiline field.</summary>
    public TextArea() : this(new TextDocument()) { }

    /// <summary>Creates a multiline view over a shared document.</summary>
    public TextArea(TextDocument document) : base(document, multiline: true)
    {
        _draft = new(document.GetText());
        _gutter = new(this);
        Composition.Add(_gutter.Rows, CompositionLayer.Content);
        Composition.Add(_gutter, CompositionLayer.Overlay);
    }

    string ICellEditor<string>.Value { get => _draft.Value; set => _draft.Begin(this, value); }

    ValueTask<Result<string, Exception>> ICellEditor<string>.CommitAsync(CancellationToken cancellationToken)
        => new(_draft.Commit(this, cancellationToken));

    void ICellEditor<string>.Cancel() => _draft.Cancel(this);

    /// <summary>Gets the multiline editor's editable declarations.</summary>
    public static new DesignTable<TextArea> DesignInfo { get; } =
        DesignTable.Extend<TextArea>(TextField.DesignInfo, static () => new TextArea())
        .Value(nameof(VisibleLines), static field => field.VisibleLines, static (field, value) => field.VisibleLines = value,
            static (TextArea field, out int value) => field.ReadLines(out value),
            static field => field.ResetVisibleLines(), CodeWriters.WholeNumber)
        .Value(nameof(WordWrap), static field => field.WordWrap, static (field, value) => field.WordWrap = value,
            static (TextArea field, out bool value) => field.ReadWrap(out value),
            static field => field.ResetWordWrap(), CodeWriters.Boolean)
        .Value(nameof(ShowLineNumbers), static field => field.ShowLineNumbers, static (field, value) => field.ShowLineNumbers = value,
            static (TextArea field, out bool value) => field.ReadNumbers(out value),
            static field => field.ResetShowLineNumbers(), CodeWriters.Boolean)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the number of lines in the field's natural height.</summary>
    public int VisibleLines
    {
        get => _visibleLines ?? DefaultVisibleLines;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            SetVisibleLines(value);
        }
    }

    /// <summary>Restores the default natural height.</summary>
    public void ResetVisibleLines() => SetVisibleLines(null);

    private void SetVisibleLines(int? value)
    {
        var affects = VisibleLines == (value ?? DefaultVisibleLines) ? Affects.None : Affects.Measure;
        if (Set(ref _visibleLines, value, affects))
        {
            DesignVisibleLinesRevision++;
            Window?.ActiveDesignSurface?.TextAreaChanged?.Invoke(this, nameof(VisibleLines));
        }
    }

    /// <summary>Gets or sets whether long lines wrap instead of scrolling horizontally.</summary>
    public bool WordWrap { get => _wrap ?? true; set => SetWrap(value); }

    /// <summary>Restores word wrapping.</summary>
    public void ResetWordWrap() => SetWrap(null);

    /// <summary>Gets or sets whether to number each hard line at its first visual row in the nonselectable gutter.</summary>
    public bool ShowLineNumbers { get => _lineNumbers ?? false; set => SetLineNumbers(value); }

    /// <summary>Hides the line-number gutter and clears its declaration.</summary>
    public void ResetShowLineNumbers() => SetLineNumbers(null);

    /// <inheritdoc/>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(10, 6);

    /// <summary>Replaces the coloured ranges. Their positions follow later committed edits.</summary>
    public void SetColoredRanges(IEnumerable<TextStyleRange> ranges) => SetTextStyles(ranges);

    internal override float FieldHeight => (float)Math.Min(float.MaxValue,
        ((double)EffectiveTheme.Metrics.RowHeight * VisibleLines) + Math.Max(0, Padding.Vertical));

    internal override float LeadingInset => ShowLineNumbers ? _gutter.Width : 0;

    private void SetWrap(bool? value)
    {
        VerifyMutable();
        bool changed = _wrap != value;
        _wrap = value;
        if (changed) { DesignWordWrapRevision++; }
        Entry.Wrapping = WordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        if (changed) { Window?.ActiveDesignSurface?.TextAreaChanged?.Invoke(this, nameof(WordWrap)); }
    }

    private void SetLineNumbers(bool? value)
    {
        if (Set(ref _lineNumbers, value, Affects.Measure | Affects.Paint))
        {
            DesignLineNumbersRevision++;
            Window?.ActiveDesignSurface?.TextAreaChanged?.Invoke(this, nameof(ShowLineNumbers));
        }
    }

    private bool ReadLines(out int value) { value = VisibleLines; return _visibleLines.HasValue; }
    private bool ReadWrap(out bool value) { value = WordWrap; return _wrap.HasValue; }
    private bool ReadNumbers(out bool value) { value = ShowLineNumbers; return _lineNumbers.HasValue; }

    internal bool HasStockResizeGutter => CompositionIfAny?.Parts is { Count: 11 } parts &&
        ReferenceEquals(parts[9].Part, _gutter.Rows) && parts[9].Layer == CompositionLayer.Content &&
        ReferenceEquals(parts[10].Part, _gutter) && parts[10].Layer == CompositionLayer.Overlay;

    internal void PaintEditorResizeGutter(in PaintContext context, TextFieldResizePaint paint)
    {
        if (ShowLineNumbers) { _gutter.PaintResize(context, paint.Entry, paint.Offset); }
    }

    private sealed class Gutter(TextArea editor) : VisualPart
    {
        private static readonly string[] _digits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];
        private readonly List<int> _lineStarts = [];
        private Font? _widthFont;
        private object? _widthCacheIdentity;
        private long _widthGeneration;
        private long _indexedRevision = -1;
        private float _digitWidth;
        private float _paintWidth;

        internal Rows Rows { get; } = new();

        internal float Width
        {
            get
            {
                Index();
                int digits = 1;
                for (int count = _lineStarts.Count; count >= 10; count /= 10) { digits++; }
                return RoundWidthOut(((double)DigitWidth() * digits) + 16);
            }
        }

        private float DigitWidth()
        {
            Font font = editor.Font;
            if (editor.Surface?.TextRenderer is not { } renderer) { return font.Size * 0.6f; }
            object cacheIdentity = renderer.RowCacheIdentity;
            long generation = renderer.FontGeneration;
            if (ReferenceEquals(_widthCacheIdentity, cacheIdentity) && _widthFont == font && _widthGeneration == generation)
            {
                return _digitWidth;
            }

            var options = renderer.ShortcutOptions(font, float.PositiveInfinity);
            double widest;
            // Shaping a later digit can reject a face used by earlier digits in this pass.
            do
            {
                generation = renderer.FontGeneration;
                widest = 0;
                foreach (string digit in _digits)
                {
                    using var layout = renderer.Prepare(digit, font, options);
                    widest = Math.Max(widest, layout.Value.Width);
                }
            }
            while (generation != renderer.FontGeneration);

            // Retain the full shaped width when converting the digit cell to logical float geometry.
            _digitWidth = RoundWidthOut(widest);
            _widthFont = font;
            _widthCacheIdentity = cacheIdentity;
            _widthGeneration = generation;
            return _digitWidth;
        }

        private static float RoundWidthOut(double width)
        {
            float rounded = (float)width;
            return rounded < width ? MathF.BitIncrement(rounded) : rounded;
        }

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Prepare(PreparationContext context)
        {
            if (!context.IsPainting || !editor.ShowLineNumbers) { return; }
            _paintWidth = Width;
            Rows.Prepare(context);
            try { PrepareVisible(context.Theme, editor.EntryBounds); }
            catch { Rows.Clear(); throw; }
        }

        public override void Paint(in PaintContext context)
        {
            if (!editor.ShowLineNumbers) { return; }
            PaintPrepared(context, editor.EntryBounds);
        }

        internal void PaintResize(in PaintContext context, RectangleF viewport, PointF offset)
        {
            if (context.Canvas.Text is not { } renderer) { return; }
            _paintWidth = Width;
            Rows.Prepare(new(editor, context.Theme, context.Font, context.Canvas.Scale, viewport.Size,
                isPainting: true, paintTextRenderer: renderer));
            try
            {
                using var layout = editor.Entry.PrepareDesignGeometry(editor, context, renderer, viewport, offset, out var origin);
                PrepareVisible(context.Theme, viewport, layout.Value.Geometry, origin);
                PaintPrepared(context, viewport);
            }
            finally { Rows.Clear(); }
        }

        private void PaintPrepared(in PaintContext context, RectangleF text)
        {
            try
            {
                float width = _paintWidth;
                var area = new RectangleF(0, 0, width, text.Bottom + editor.Padding.Bottom);
                float divider = context.Theme.Metrics.BorderWidth;
                var marks = new Visuals.RectangleFills(new(area, context.Theme.Card),
                    new(new(width - divider, 0, divider, area.Height), context.Theme.Border));
                marks.Paint(context.Canvas);
                using var clip = context.Canvas.Clip(area);
                Rows.Paint(context);
            }
            finally { Rows.Clear(); }
        }

        private void PrepareVisible(Theme theme, RectangleF viewport, TextGeometry? projected = null, DevicePoint origin = default)
        {
            Index();
            float width = _paintWidth;
            int offset = projected is not null
                ? projected.HitTest(new((float)(viewport.Left - origin.X), (float)(viewport.Top - origin.Y))).Index
                : editor.Entry.TryHit(new(viewport.Left, viewport.Top), out var hit, clamp: true) ? hit.Index : 0;
            int index = _lineStarts.BinarySearch(offset);
            if (index < 0) { index = Math.Max(0, ~index - 1); }
            Span<char> number = stackalloc char[12];
            for (; index < _lineStarts.Count; index++)
            {
                RectangleF position = projected is null ? editor.Entry.CaretBounds(_lineStarts[index], TextAffinity.Forward)
                    : projected.GetCaretBounds(_lineStarts[index], TextAffinity.Forward);
                if (projected is not null) { position.Offset((float)origin.X, (float)origin.Y); }
                if (position.Y >= viewport.Bottom) { break; }
                if (position.Bottom <= viewport.Top) { continue; }
                if (!(index + 1).TryFormat(number, out int count, provider: System.Globalization.CultureInfo.InvariantCulture)) { break; }
                for (int digit = 0; digit < count; digit++)
                {
                    var cell = new RectangleF(width - 8 - (_digitWidth * (count - digit)), position.Y, _digitWidth, position.Height);
                    Rows.AddText(_digits[number[digit] - '0'], cell, theme.MutedForeground, Alignment.Center,
                        font: null, trimming: TextTrimming.None);
                }
            }
        }

        private void Index()
        {
            if (_indexedRevision == editor.Document.Revision) { return; }
            using var read = editor.Document.Read();
            var text = read.Span;
            _lineStarts.Clear();
            _lineStarts.Add(0);
            int start = 0;
            while (start < text.Length)
            {
                int end = HardLineBreak.Find(text, start, out int length);
                if (length == 0) { break; }
                start = end + length;
                _lineStarts.Add(start);
            }
            _indexedRevision = read.Revision;
        }
    }
}

