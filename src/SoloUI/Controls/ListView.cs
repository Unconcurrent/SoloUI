using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

// Design: ListView.
// Look: No border of its own; rows RowHeight high with FieldPadding and text 13. The hovered row fills the hover mix
//   of the background; selected rows fill Selection, or the inactive selection colour without keyboard focus; the
//   focused row adds a 1 px Ring outline inside. Text stays Foreground on Selection. SPECIFICATION.md wins on any
//   conflict; sizes are logical units, colours are theme roles.
// Behaviour: Click selects; Ctrl+Click toggles and Shift+Click extends in multiple mode. Up, Down, Home, End, PageUp
//   and PageDown move focus and selection; Shift extends; Ctrl moves focus only and Space selects. Typing jumps to the
//   next item starting with the typed prefix. Selection survives scrolling.
/// <summary>A painted list of text items read from an <see cref="ItemSource"/> (section 20).</summary>
/// <remarks>Only visible rows are read and painted; ten million items create no control per item.</remarks>
public class ListView : ItemView
{
    private ItemSource? _source;
    private long _recordSequence;

    /// <summary>Gets the metadata for this list and its inherited item-view declarations.</summary>
    public static new DesignTable<ListView> DesignInfo { get; } = DesignTable.Extend(ItemView.DesignInfo, static () => new ListView())
        .CodeOnly(nameof(Items), "The application supplies the indexed data binding.")
        .CodeOnly(nameof(Records), "The application supplies the current keyed records.")
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the items, or null for none.</summary>
    /// <remarks>A new source clears the selection and scrolls to the top.</remarks>
    public ItemSource? Items
    {
        get => _source;
        set
        {
            ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
            if (_source != value)
            {
                _source = value;
                SourceReplaced();
            }
        }
    }

    /// <summary>Gets or replaces in-memory records, preserving the selection of surviving keys.</summary>
    /// <remarks>Use a unique string key per record. A null value clears the source.</remarks>
    public IReadOnlyList<ListRecord>? Records
    {
        get
        {
            if (_source is not CollectionItemSource<BoundRecord> source) return null;
            var copy = new ListRecord[source.Count];
            for (int index = 0; index < copy.Length; index++) copy[index] = source.GetItem(index).Value;
            return copy;
        }
        set
        {
            VerifyMutable();
            if (value is null) { Items = null; return; }
            var source = _source as CollectionItemSource<BoundRecord>;
            var keys = new Dictionary<string, long>(source?.Count ?? 0, StringComparer.Ordinal);
            if (source is not null)
            {
                for (int index = 0; index < source.Count; index++)
                {
                    var record = source.GetItem(index);
                    keys.Add(record.Value.Key, record.Id);
                }
            }

            var replacement = new BoundRecord[value.Count];
            for (int index = 0; index < replacement.Length; index++)
            {
                var record = value[index];
                ArgumentException.ThrowIfNullOrEmpty(record.Key);
                ArgumentNullException.ThrowIfNull(record.Text);
                if (!keys.TryGetValue(record.Key, out long id)) keys.Add(record.Key, id = checked(++_recordSequence));
                replacement[index] = new(record, id);
            }

            if (source is not null) source.ReplaceItems(replacement);
            else Items = ItemSource.FromItems(replacement, static item => item.Value.Text, static item => item.Id);
        }
    }

    /// <summary>Gets a published record at its current position, or null if no record is there.</summary>
    public ListRecord? GetRecord(int index) => _source is CollectionItemSource<BoundRecord> source && (uint)index < (uint)source.Count
        ? source.GetItem(index).Value : null;

    /// <summary>Gets the focused record when it is selected in this list.</summary>
    public ListRecord? GetSelectedRecord() => IsSelected(FocusedIndex) ? GetRecord(FocusedIndex) : null;

    private readonly record struct BoundRecord(ListRecord Value, long Id);

    private protected override ItemSource? Source => _source;

    private protected override void PrepareRow(Rows rows, Theme theme, int index, RectangleF row, Color foreground) =>
        AddRowText(rows, theme, CachedText(index), row, foreground, Alignment.Start);
}

/// <summary>A named row in an in-memory list. The key identifies the row across refreshes.</summary>
public readonly record struct ListRecord(string Key, string Text);
