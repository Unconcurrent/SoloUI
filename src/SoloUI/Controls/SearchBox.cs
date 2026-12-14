// Design: SearchBox.
// Look: TextBox field with a SmallIconSize search icon MutedForeground at FieldPadding from the start and the text
//   IconGap after it; a Ghost 18-unit clear column with a centered SmallIconSize x, shown only while there is
//   text. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Enter raises the search event; Escape clears the text first and then bubbles; the clear button clears and
//   keeps focus in the field.

using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>A single-line field that can invoke a search and clear the current query.</summary>
public class SearchBox : TextBox
{
    private const float _clearWidth = 18;
    private readonly FieldIcon _searchGlyph;
    private readonly FieldIcon _clear;
    private readonly UIEvent<EventArgs> _search;

    /// <summary>Creates an empty search field.</summary>
    public SearchBox() : this(new TextDocument()) { }

    /// <summary>Creates a search field over the supplied document.</summary>
    public SearchBox(TextDocument document) : base(document)
    {
        _searchGlyph = new("search");
        _clear = new("x", ClearQuery) { Visible = document.Length != 0 };
        _search = new(this, DeliverSearch);
        AddPart(_searchGlyph, above: true);
        AddPart(_clear, above: true);
    }

    /// <summary>Gets the search-field construction and event declarations.</summary>
    public static new DesignTable<SearchBox> DesignInfo { get; } =
        DesignTable.Extend<SearchBox>(TextBox.DesignInfo, static () => new SearchBox())
        .Event<EventArgs>(nameof(Search), static (field, handler) => field.Search += handler,
            static (field, handler) => field.Search -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Occurs when Enter requests a search for the current text.</summary>
    public event UIHandler<EventArgs>? Search
    {
        add => _search.Add(value);
        remove => _search.Remove(value);
    }

    internal override float LeadingInset => EffectiveTheme.Metrics.SmallIconSize + EffectiveTheme.Metrics.IconGap;
    internal override float TrailingInset => Document.Length == 0 ? 0 : _clearWidth + EffectiveTheme.Metrics.IconGap;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        var (glyph, clear) = ReadAdornmentSlots(FieldBounds.Size);
        _searchGlyph.ArrangeExact(glyph);
        _clear.ArrangeExact(clear);
    }

    internal override bool HasStockResizeAdornments => GetType() == typeof(SearchBox) &&
        CompositionIfAny?.Parts.Count == 9 && Children is [var glyph, var clear] &&
        ReferenceEquals(glyph, _searchGlyph) && ReferenceEquals(clear, _clear) &&
        _searchGlyph.HasStockResizePaint && _clear.HasStockResizePaint;

    internal override (FieldAdornment First, FieldAdornment Second) ReadResizeAdornments(SizeF size, RectangleF field)
    {
        var slots = ReadAdornmentSlots(field.Size);
        return (new(_searchGlyph, slots.Glyph), new(_clear, slots.Clear));
    }

    internal (RectangleF Glyph, RectangleF Clear) ReadAdornmentSlots(SizeF field)
    {
        var metrics = EffectiveTheme.Metrics;
        var padding = Padding;
        float icon = metrics.SmallIconSize;
        float right = Math.Max(0, field.Width - padding.Right);
        float width = Math.Min(_clearWidth, Math.Max(0, right - padding.Left - icon));
        float edge = Math.Min(metrics.BorderWidth, field.Height / 2);
        return (new(padding.Left, (field.Height - icon) / 2, icon, icon),
            new(right - width, edge, width, Math.Max(0, field.Height - (2 * edge))));
    }

    /// <inheritdoc/>
    protected override ValueTask OnTextChanged(EventArgs e)
    {
        _clear.Visible = Document.Length != 0;
        return base.OnTextChanged(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (e.Modifiers == KeyModifiers.None && HasKeyboardFocus)
        {
            if (e.Key is Key.Enter or Key.NumpadEnter)
            {
                e.Handled = true;
                return _search.InvokeAsync(EventArgs.Empty);
            }
            if (e.Key == Key.Escape && Document.Length != 0 && !ReadOnly) { Text = ""; }
        }
        return base.OnKeyDown(e);
    }

    /// <summary>Handles a search request before public subscribers.</summary>
    protected virtual ValueTask OnSearch(EventArgs e) => default;

    private ValueTask DeliverSearch(object sender, EventArgs args) => OnSearch(args);

    private ValueTask ClearQuery(object sender, ActivationEventArgs e)
    {
        if (!ReadOnly) { Text = ""; }
        Focus();
        return default;
    }
}

