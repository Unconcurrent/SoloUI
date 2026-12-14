namespace SoloUI.Text;

// The cache token never holds the Rows visual or its owner.
internal sealed class RowTextBatch
{
    private long _sequence;
    private int _recentEntryLimit;

    internal RowTextBatch(object cacheIdentity, TextRecyclingGroup? recyclingGroup = null)
    {
        CacheIdentity = cacheIdentity;
        RecyclingGroup = recyclingGroup;
    }

    internal object CacheIdentity { get; }
    internal TextRecyclingGroup? RecyclingGroup { get; }
    internal long Active { get; private set; }
    internal long Completed { get; private set; }
    internal bool RetainRecentEntries { get; set; }
    internal int KeepEntries => RetainRecentEntries ? _recentEntryLimit : 0;

    internal static RowTextBatch Begin(ref RowTextBatch? batch, object cacheIdentity, TextRecyclingGroup? recyclingGroup = null)
    {
        if (batch?.CacheIdentity != cacheIdentity || batch.RecyclingGroup != recyclingGroup)
        {
            batch?.Retire();
            batch = new(cacheIdentity, recyclingGroup);
        }
        batch.Begin();
        return batch;
    }

    internal void Begin() => Active = ++_sequence;

    internal void Complete(int preparedCells = 0)
    {
        _recentEntryLimit = Math.Min(341, preparedCells) * 3;
        Completed = Active;
        Active = 0;
    }

    internal void Abort() => Active = 0;

    internal void Retire()
    {
        _recentEntryLimit = 0;
        RetainRecentEntries = false;
        Active = 0;
        Completed = 0;
    }
}

internal sealed class TextRecyclingGroup;
