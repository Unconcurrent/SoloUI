namespace SoloUI.Controls;

// Only validation can create this marker. The producer retains its fixed index and its lookup costs.
internal sealed class PreparedItemOrder : IItemOrderSnapshot
{
    private readonly IItemOrderSnapshot _snapshot;

    private PreparedItemOrder(IItemOrderSnapshot snapshot, int count)
    {
        _snapshot = snapshot;
        Count = count;
    }

    public int Count { get; }

    public long GetKey(int index) => _snapshot.GetKey(index);

    public int IndexOfKey(long key) => _snapshot.IndexOfKey(key);

    internal static Result<IItemOrderSnapshot, Exception> Prepare(IItemOrderSnapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
        if (snapshot is PreparedItemOrder) { return new(snapshot); }
        int count = snapshot.Count;
        bool valid = IsValid(snapshot, count, sameMembershipAs: null, cancellationToken);
        if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
        return valid ? new(new PreparedItemOrder(snapshot, count)) :
            new(new InvalidOperationException("The order snapshot has an inconsistent index."));
    }

    internal static bool IsValid(IItemOrderSnapshot next, int count, IItemOrderSnapshot? sameMembershipAs,
        CancellationToken cancellationToken)
    {
        if (count < 0 || sameMembershipAs is { } basis && basis.Count != count) { return false; }
        bool checkIndex = next is not PreparedItemOrder;
        if (!checkIndex && sameMembershipAs is null) { return true; }
        for (int index = 0; index < count; index++)
        {
            if ((index & 255) == 0 && cancellationToken.IsCancellationRequested) { return false; }
            long key = next.GetKey(index);
            if (checkIndex && next.IndexOfKey(key) != index || sameMembershipAs is { } current && current.IndexOfKey(key) < 0)
            {
                return false;
            }
        }
        return true;
    }
}
