namespace SoloUI.Controls;

/// <summary>A fixed indexed membership and order of distinct stable record keys, independent of later binding changes.</summary>
public interface IItemOrderSnapshot
{
    /// <summary>Validates a fixed indexed order so a table query can publish it without repeating the index scan.</summary>
    /// <param name="snapshot">The fixed snapshot to validate. Its count and key mappings must not change.</param>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>The prepared order, or a failure when the index is inconsistent or validation was canceled.</returns>
    /// <remarks>
    /// Call this on the producer's execution context. This method reads the snapshot on the calling thread and does not copy
    /// its keys or move source callbacks to another thread. A prepared order still delegates lookups to the supplied snapshot.
    /// </remarks>
    public static Result<IItemOrderSnapshot, Exception> Prepare(IItemOrderSnapshot snapshot, CancellationToken cancellationToken = default)
        => PreparedItemOrder.Prepare(snapshot, cancellationToken);

    /// <summary>Gets the number of records in this order.</summary>
    int Count { get; }

    /// <summary>Gets the key of the record at <paramref name="index"/>.</summary>
    /// <param name="index">A position in this snapshot.</param>
    /// <returns>The stable record key.</returns>
    long GetKey(int index);

    /// <summary>Finds a record's position in this order.</summary>
    /// <param name="key">The stable record key.</param>
    /// <returns>The position, or -1 when the record was absent.</returns>
    int IndexOfKey(long key);
}
