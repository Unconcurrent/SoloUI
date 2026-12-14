using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace SoloUI.Controls;

/// <summary>The typed record binding for a <see cref="ComboBox"/>.</summary>
/// <typeparam name="TItem">The type of record.</typeparam>
public sealed class ComboBoxItems<TItem> where TItem : notnull
{
    private readonly ComboBox _owner;
    private readonly Func<TItem, string> _text;
    private readonly Func<TItem, long> _key;

    internal ComboBoxItems(ComboBox owner, Func<TItem, string> text, Func<TItem, long> key)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(key);
        _owner = owner;
        _text = text;
        _key = key;
    }

    /// <summary>Replaces the choices in enumeration order and keeps the committed record by key if present.</summary>
    /// <remarks>Choices are read on demand. A failure preparing previously observed choices leaves the old binding in place.</remarks>
    /// <exception cref="InvalidOperationException">Another binding or plain string items replaced this binding.</exception>
    public void ReplaceItems(IEnumerable<TItem> items) => _owner.PublishBoundItems(this, items, replace: true);

    /// <summary>Reads the committed record if this binding still has a selection.</summary>
    public bool TryGetSelectedItem([MaybeNullWhen(false)] out TItem item)
    {
        int index = _owner.SelectedIndex;
        if (index >= 0 && Published is { } labels)
        {
            item = labels.Source.GetItem(index);
            return true;
        }

        item = default;
        return false;
    }

    internal Labels? Published => _owner.Items is Labels labels && ReferenceEquals(labels.Binding, this) ? labels : null;

    internal Labels Prepare(IEnumerable<TItem> items)
    {
        var next = ItemSource.FromItems(items, _text, ReadKey);
        if (Published is { } previous) { next.ValidateObserved(previous.Source); }
        return new(this, next);
    }

    private long ReadKey(TItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _key(item);
    }

    internal sealed class Labels(ComboBoxItems<TItem> binding, CollectionItemSource<TItem> source) : IReadOnlyList<string>
    {
        internal ComboBoxItems<TItem> Binding { get; } = binding;
        internal CollectionItemSource<TItem> Source { get; } = source;

        public int Count => Source.Count;
        public string this[int index] => Source.GetText(index);

        public IEnumerator<string> GetEnumerator()
        {
            for (int index = 0; index < Count; index++) { yield return this[index]; }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
