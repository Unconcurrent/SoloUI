using System.Collections;

namespace SoloUI.Controls;

/// <summary>The pages of a <see cref="TabView"/>, in tab order.</summary>
/// <remarks>Create one with a collection expression to fill a view's <see cref="TabView.Pages"/> when it is constructed.</remarks>
public sealed class TabPageCollection : IReadOnlyList<TabPage>
{
    private readonly TabView? _owner;
    private readonly List<TabPage>? _pending;

    /// <summary>Creates a collection of pages for a view still being constructed.</summary>
    public TabPageCollection() => _pending = [];

    internal TabPageCollection(TabView owner) => _owner = owner;

    /// <summary>Gets the number of pages.</summary>
    public int Count => _owner?.PublicChildCount ?? Pending.Count;

    private List<TabPage> Pending => _pending ?? throw new InvalidOperationException("The collection belongs to a view.");

    /// <summary>Gets the page at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <returns>The page.</returns>
    public TabPage this[int index] => _owner is { } owner ? (TabPage)owner.PublicChild(index) : Pending[index];

    /// <summary>Adds <paramref name="page"/> as the last tab.</summary>
    /// <param name="page">A page without a parent.</param>
    /// <exception cref="InvalidOperationException">The page already has a parent.</exception>
    public void Add(TabPage page) => Insert(Count, page);

    /// <summary>Inserts <paramref name="page"/> at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0 to <see cref="Count"/>.</param>
    /// <param name="page">A page without a parent.</param>
    /// <exception cref="InvalidOperationException">The page already has a parent.</exception>
    public void Insert(int index, TabPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_owner is { } owner)
        {
            owner.InsertPublicChild(index, page);
            return;
        }

        ObjectDisposedException.ThrowIf(page.IsDisposingOrDisposed, page);
        if (page.Parent is not null || Pending.Contains(page))
        {
            throw new InvalidOperationException("The page already has a parent or is already in the collection.");
        }

        Pending.Insert(index, page);
    }

    /// <summary>Removes <paramref name="page"/>, detaching it without disposing it.</summary>
    /// <param name="page">The page to remove.</param>
    /// <returns>True when the view had the page.</returns>
    public bool Remove(TabPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_owner is not { } owner)
        {
            return Pending.Remove(page);
        }

        if (owner.IndexOfPublicChild(page) < 0)
        {
            return false;
        }

        owner.RemoveChild(page);
        return true;
    }

    /// <summary>Removes the page at <paramref name="index"/>, detaching it without disposing it.</summary>
    /// <param name="index">The position, from 0.</param>
    public void RemoveAt(int index) => Remove(this[index]);

    /// <summary>Moves the page at <paramref name="from"/> to <paramref name="to"/>, keeping its state and selection.</summary>
    /// <param name="from">The page's position.</param>
    /// <param name="to">Its new position.</param>
    public void Move(int from, int to)
    {
        if (_owner is { } owner)
        {
            owner.MovePage(from, to);
            return;
        }

        // Both positions are checked before anything moves, so a refused move loses nothing.
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, Pending.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, Pending.Count);
        var page = Pending[from];
        Pending.RemoveAt(from);
        Pending.Insert(to, page);
    }

    /// <summary>Gets the position of <paramref name="page"/>, or -1.</summary>
    /// <param name="page">The page to look for.</param>
    /// <returns>Its position.</returns>
    public int IndexOf(TabPage page) => _owner is { } owner ? owner.IndexOfPublicChild(page) : Pending.IndexOf(page);

    /// <inheritdoc/>
    public IEnumerator<TabPage> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Moves the pages of a collection made by a collection expression into this view's collection.</summary>
    internal void MoveFrom(TabPageCollection source)
    {
        ArgumentNullException.ThrowIfNull(source);
        foreach (var page in source.Pending.ToArray())
        {
            source.Pending.Remove(page);
            Add(page);
        }
    }
}
