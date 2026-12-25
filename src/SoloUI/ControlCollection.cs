using System.Collections;

namespace SoloUI;

/// <summary>The public children of a container, in order, or a list of controls waiting to be given to a container.</summary>
/// <remarks>
/// <para>
/// A container's own collection parents what is added to it. A collection created on its own, such as by a collection
/// expression in an object initializer (<c>Controls = [label, field]</c>), only holds controls: assigning it to a
/// container's <c>Controls</c> moves them into the container's own collection, in order, and leaves it empty.
/// </para>
/// <para>Adding a control that already has a parent, or adding one twice, throws <see cref="InvalidOperationException"/>.</para>
/// </remarks>
public sealed class ControlCollection : IReadOnlyList<Control>
{
    private readonly Control? _owner;
    private readonly List<Control>? _pending;

    /// <summary>Creates an empty collection not owned by any container.</summary>
    public ControlCollection()
    {
        _pending = [];
    }

    internal ControlCollection(Control owner)
    {
        _owner = owner;
    }

    /// <summary>Gets the number of controls.</summary>
    public int Count => _owner?.PublicChildCount ?? Pending.Count;

    private List<Control> Pending => _pending ?? throw new InvalidOperationException("The collection is owned.");

    /// <summary>Gets the control at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the collection.</exception>
    public Control this[int index] => _owner is { } owner ? owner.PublicChild(index) : Pending[index];

    /// <summary>Adds <paramref name="control"/> at the end.</summary>
    /// <param name="control">The control to add.</param>
    /// <exception cref="InvalidOperationException">The control already has a parent or is already in the collection.</exception>
    public void Add(Control control) => Insert(Count, control);

    /// <summary>Inserts <paramref name="control"/> at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0 to <see cref="Count"/>.</param>
    /// <param name="control">The control to insert.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside 0 to <see cref="Count"/>.</exception>
    /// <exception cref="InvalidOperationException">The control already has a parent or is already in the collection.</exception>
    public void Insert(int index, Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (_owner is { } owner)
        {
            owner.InsertPublicChild(index, control);
            return;
        }

        ObjectDisposedException.ThrowIf(control.IsDisposingOrDisposed, control);
        if (control.Parent is not null || Pending.Contains(control))
        {
            throw new InvalidOperationException("The control already has a parent or is already in the collection.");
        }

        Pending.Insert(index, control);
    }

    /// <summary>Moves the control at <paramref name="from"/> to <paramref name="to"/> while it stays attached.</summary>
    /// <remarks>
    /// The control keeps its focus, capture and state. A later control is drawn above an earlier one, so moving a control
    /// to the end raises it.
    /// </remarks>
    /// <param name="from">The present position.</param>
    /// <param name="to">The position it has afterwards.</param>
    /// <exception cref="ArgumentOutOfRangeException">A position is outside the collection.</exception>
    public void Move(int from, int to)
    {
        if (_owner is { } owner)
        {
            owner.MovePublicChild(from, to);
            return;
        }

        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, Pending.Count);
        var control = Pending[from];
        Pending.RemoveAt(from);
        Pending.Insert(to, control);
    }

    /// <summary>Removes <paramref name="control"/>, detaching it from the container.</summary>
    /// <param name="control">The control to remove.</param>
    /// <returns><see langword="true"/> when it was in the collection.</returns>
    public bool Remove(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (_owner is not { } owner)
        {
            return Pending.Remove(control);
        }

        if (owner.IndexOfPublicChild(control) < 0)
        {
            return false;
        }

        owner.RemoveChild(control);
        return true;
    }

    /// <summary>Removes the control at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the collection.</exception>
    public void RemoveAt(int index) => Remove(this[index]);

    /// <summary>Removes every control, last first.</summary>
    public void Clear()
    {
        // One tree operation: the container learns the net change once every control left.
        Control.InTreeOperation(this, static collection =>
        {
            for (var index = collection.Count - 1; index >= 0; index--)
            {
                collection.RemoveAt(index);
            }

            return default;
        }).ThrowIfAny();
    }

    /// <summary>Gets the position of <paramref name="control"/>, or -1 when it is not in the collection.</summary>
    /// <param name="control">The control to look for.</param>
    /// <returns>The position, or -1.</returns>
    public int IndexOf(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return _owner is { } owner ? owner.IndexOfPublicChild(control) : Pending.IndexOf(control);
    }

    /// <summary>Gets whether <paramref name="control"/> is in the collection.</summary>
    /// <param name="control">The control to look for.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool Contains(Control control) => IndexOf(control) >= 0;

    /// <summary>Returns an enumerator over the controls in order, which allocates nothing.</summary>
    /// <returns>The enumerator.</returns>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<Control> IEnumerable<Control>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Moves every control of <paramref name="source"/>, an unowned collection, into this owned one.</summary>
    internal void MoveFrom(ControlCollection source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_owner is null || source._owner is not null)
        {
            throw new ArgumentException("Only a new collection, such as a collection expression, can be assigned.", nameof(source));
        }

        // Each control leaves the new list before it is added, so a failing addition, such as a throwing attach callback
        // after the control was inserted, leaves the rest in the new list and none in both.
        Control.InTreeOperation((Target: this, Pending: source.Pending), static state =>
        {
            while (state.Pending.Count > 0)
            {
                var control = state.Pending[0];
                state.Pending.RemoveAt(0);
                state.Target.Add(control);
            }

            return default;
        }).ThrowIfAny();
    }

    /// <summary>Enumerates the controls of a collection in order.</summary>
    public struct Enumerator : IEnumerator<Control>
    {
        private readonly ControlCollection _collection;
        private int _index;

        internal Enumerator(ControlCollection collection)
        {
            _collection = collection;
            _index = -1;
        }

        /// <summary>Gets the current control.</summary>
        public readonly Control Current => _collection[_index];

        readonly object IEnumerator.Current => Current;

        /// <summary>Moves to the next control.</summary>
        /// <returns><see langword="false"/> after the last control.</returns>
        public bool MoveNext() => ++_index < _collection.Count;

        /// <summary>Moves back before the first control.</summary>
        public void Reset() => _index = -1;

        /// <summary>Does nothing; the enumerator holds no resources.</summary>
        public readonly void Dispose()
        {
        }
    }
}
