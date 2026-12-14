namespace SoloUI.Controls;

/// <summary>Creates or updates the control for a record during layout.</summary>
/// <param name="item">The record and its position at this invocation.</param>
/// <param name="recycled">An idle control from this generator, or null.</param>
/// <returns>The detached control to show for the record.</returns>
public delegate Control VirtualItemGenerator(VirtualItemBinding item, Control? recycled);

/// <summary>Identifies the ordered binding and record a generated item represents.</summary>
/// <remarks>Use the original source and key in deferred work. Index describes the position at generator entry.</remarks>
public readonly struct VirtualItemBinding
{
    internal VirtualItemBinding(ItemSource source, long key, int index) => (Source, Key, Index) = (source, key, index);

    /// <summary>Gets the source supplying this record.</summary>
    public ItemSource Source { get; }

    /// <summary>Gets the stable record key.</summary>
    public long Key { get; }

    /// <summary>Gets the position when the generator was called.</summary>
    public int Index { get; }
}
