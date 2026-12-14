using System.Drawing;

namespace SoloUI.Text;

/// <summary>An immutable snapshot of shaped and wrapped text in logical units.</summary>
/// <remarks>Snapshots retain their own storage and can be kept after caches are evicted or the window scale changes.</remarks>
public sealed partial class TextLayout
{
    private TextGeometry? _geometry;
    private readonly object _geometryLock = new();
    private readonly LayoutLine[] _lines;

    internal TextLayout(string text, Font font, TextLayoutOptions options, LayoutLine[] lines, double width, double height)
    {
        Text = text;
        Font = font;
        Options = options;
        _lines = lines;
        Size = new((float)width, (float)height);
        TextLine[] descriptions = new TextLine[lines.Length];
        for (int index = 0; index < lines.Length; index++) { descriptions[index] = new(lines[index]); }
        Lines = Array.AsReadOnly(descriptions);
    }

    /// <summary>Gets the complete original text, including any hidden trimmed suffix.</summary>
    public string Text { get; }
    /// <summary>Gets the font request used for layout.</summary>
    public Font Font { get; }
    /// <summary>Gets the complete logical layout options.</summary>
    public TextLayoutOptions Options { get; }
    /// <summary>Gets the measured logical size, including line heights.</summary>
    public SizeF Size { get; }
    /// <summary>Gets immutable metadata for every visual line.</summary>
    public IReadOnlyList<TextLine> Lines { get; }
    internal ReadOnlySpan<LayoutLine> PreparedLines => _lines;

    /// <summary>Gets a zero-width logical caret rectangle, preserving the selected side of a soft wrap.</summary>
    /// <remarks>Positions inside a grapheme snap back to its start. The caller supplies the visible caret thickness.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The index is outside the text, or the affinity is invalid.</exception>
    public RectangleF GetCaretBounds(int index, TextAffinity affinity = TextAffinity.Forward) => Geometry.GetCaretBounds(index, affinity);

    /// <summary>Finds the nearest grapheme caret and its visual line for a point relative to the layout origin.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A point coordinate is non-finite.</exception>
    public TextHitTest HitTest(PointF point) => Geometry.HitTest(point);

    /// <summary>Copies the logical rectangles covering a source range and returns their count.</summary>
    /// <remarks>
    /// An empty destination queries the required count. Partial graphemes expand to their boundaries; hidden suffixes share the ellipsis
    /// rectangle. A zero-width rectangle marks a selected line break. No bytes are written when the destination is too short.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The source range is outside the text.</exception>
    /// <exception cref="ArgumentException">A nonempty destination cannot hold every rectangle.</exception>
    public int CopySelectionRectangles(int start, int length, Span<RectangleF> destination)
        => Geometry.CopySelectionRectangles(start, length, destination);

    internal TextGeometry Geometry
    {
        get
        {
            lock (_geometryLock)
            {
                TextGeometry geometry = _geometry ??= new();
                geometry.Prepare(Text, new TextLineView(PreparedLines));
                return geometry;
            }
        }
    }

    internal long StorageBytes
    {
        get
        {
            long bytes = 256 + ((long)Text.Length * 2) + ((long)_lines.Length * 160);
            foreach (LayoutLine line in _lines)
            {
                bytes += ((long)line.Run.Glyphs.Length * TextRunGlyph.EstimatedBytes) + ((long)line.Run.Clusters.Length * 32);
            }

            // Snapshot metadata can grow after its cache borrow ends; reserve the doubled-list capacity up front.
            return bytes + 256 + (64L * (Text.Length + (2L * _lines.Length) + 4)) + (128L * Math.Max(4, _lines.Length));
        }
    }
}

internal readonly record struct LayoutLine(int Start, int Length, int ConsumedLength, int VisibleLength, TextRun Run,
    double Width, double X, double Y, double Height, double Baseline, bool IsTrimmed);
