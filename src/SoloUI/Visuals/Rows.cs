using System.Drawing;
using SoloUI.Text;
using Font = SoloUI.Text.Font;

namespace SoloUI.Visuals;

/// <summary>Prepares and draws the visible text cells of a view using the owner's shared font and layout caches.</summary>
/// <remarks>Use one batch for an arranged visible region. The batch retains no layouts after painting or clearing.</remarks>
public sealed class Rows : ControlPart
{
    private Cell[] _cells = [];
    private int _count;
    private TextRenderer? _renderer;
    private Font? _font;
    private RowTextBatch? _rowBatch;

    /// <summary>Creates an empty batch to adopt in a control's composition.</summary>
    public Rows() { }

    /// <summary>Starts a batch during the owning visual's preparation callback.</summary>
    /// <param name="context">The synchronous preparation context of the visual that will draw the batch.</param>
    public void Prepare(PreparationContext context) => Prepare(context, retainRecentEntries: false);

    internal void Prepare(PreparationContext context, bool retainRecentEntries)
    {
        if (Owner != context.Owner || !context.IsPainting)
        {
            throw new InvalidOperationException("Prepare a row batch for its owner immediately before painting.");
        }

        Clear();
        var renderer = context.TextRenderer
            ?? throw new InvalidOperationException("Preparing rows requires a live surface.");
        _renderer = renderer;
        _font = context.Font;
        var batch = RowTextBatch.Begin(ref _rowBatch, renderer.RowCacheIdentity);
        batch.RetainRecentEntries = retainRecentEntries;
    }

    /// <summary>Prepares one visible cell's single line, centred vertically and trimmed with an ellipsis.</summary>
    public void AddText(string text, RectangleF bounds, Color color, Alignment alignment) =>
        AddText(text, bounds, color, alignment, null, TextTrimming.CharacterEllipsis);

    /// <returns>The laid-out width of the text, so a neighbouring cell can take the room that is left.</returns>
    internal float AddText(string text, RectangleF bounds, Color color, Alignment alignment, Font? font, TextTrimming trimming)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_renderer is not { } renderer || _font is not { } baseFont)
        {
            throw new InvalidOperationException("Begin row preparation before adding a cell.");
        }
        if (text.Length == 0 || bounds.Width <= 0 || bounds.Height <= 0) { return 0; }

        font ??= baseFont;
        var options = renderer.ShortcutOptions(font, bounds.Width, trimming: trimming,
            horizontalAlignment: alignment);
        using var layout = renderer.Prepare(text, font, options, _rowBatch);
        if (_count == _cells.Length) { Array.Resize(ref _cells, Math.Max(8, checked(_count * 2))); }
        _cells[_count++] = new Cell { Layout = layout.Retain(), Bounds = bounds, Color = color };
        return (float)layout.Value.Width;
    }

    /// <summary>Draws the prepared cells with the owner's current canvas and releases their borrows.</summary>
    public void Paint(in PaintContext context)
    {
        try
        {
            if (_renderer is not { } renderer || !ReferenceEquals(renderer, context.Canvas.Text))
            {
                throw new InvalidOperationException("Paint the prepared rows in their own frame.");
            }

            for (int index = 0; index < _count; index++)
            {
                ref Cell cell = ref _cells[index];
                if (context.Damage.IntersectsWith(cell.Bounds))
                {
                    renderer.DrawPrepared(context.Canvas, cell.Layout.Value, cell.Bounds, cell.Color, Alignment.Center);
                }
            }
            _rowBatch?.Complete(_count);
        }
        finally { Clear(); }
    }

    /// <summary>Releases a prepared batch when its visual cannot finish painting.</summary>
    public void Clear()
    {
        for (int index = 0; index < _count; index++) { _cells[index].Layout.Dispose(); }
        _count = 0;
        _font = null;
        _renderer = null;
        _rowBatch?.Abort();
    }

    internal override void Released()
    {
        Clear();
        _rowBatch?.Retire();
        _rowBatch = null;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Released(); _cells = []; }
        base.Dispose(disposing);
    }

    private struct Cell
    {
        internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Pin Layout;
        internal RectangleF Bounds;
        internal Color Color;
    }
}
