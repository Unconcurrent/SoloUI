namespace SoloUI.Text;

// Internal view invalidation is a separate phase from application notification. A shared edit first updates all views.
internal sealed class TextDependencies
{
    private Registration? _first;
    private Registration? _last;
    private int _dispatchDepth;
    private bool _needsSweep;

    internal IDisposable Add(Action<TextChange>? apply, Action? publish)
    {
        Registration registration = new(this, apply, publish);
        if (_last is { } last) { last.Next = registration; }
        else { _first = registration; }
        _last = registration;
        return registration;
    }

    internal void Commit(TextChange change)
    {
        Registration? boundary = _last;
        CleanupFailures failures = default;
        _dispatchDepth++;
        try
        {
            for (Registration? entry = _first; entry is not null; entry = entry.Next)
            {
                failures.Capture((Entry: entry, Change: change), static work => work.Entry.Apply?.Invoke(work.Change));
                if (ReferenceEquals(entry, boundary)) { break; }
            }

            for (Registration? entry = _first; entry is not null; entry = entry.Next)
            {
                failures.Capture((Entry: entry, change.Revision), static work => work.Entry.Publish(work.Revision));
                if (ReferenceEquals(entry, boundary)) { break; }
            }
        }
        finally
        {
            _dispatchDepth--;
            if (_dispatchDepth == 0 && _needsSweep) { Sweep(); }
        }

        failures.ThrowIfAny();
    }

    private void Removed()
    {
        if (_dispatchDepth == 0) { Sweep(); }
        else { _needsSweep = true; }
    }

    private void Sweep()
    {
        _needsSweep = false;
        Registration? previous = null;
        Registration? entry = _first;
        while (entry is not null)
        {
            Registration? next = entry.Next;
            if (entry.IsLive)
            {
                previous = entry;
            }
            else
            {
                if (previous is not null) { previous.Next = next; }
                else { _first = next; }
                entry.Next = null;
            }
            entry = next;
        }
        _last = previous;
    }

    private sealed class Registration(TextDependencies source, Action<TextChange>? apply, Action? publish) : IDisposable
    {
        private TextDependencies? _source = source;
        private Action? _publish = publish;
        private long _publishedRevision;

        internal Registration? Next { get; set; }
        internal Action<TextChange>? Apply { get; private set; } = apply;
        internal bool IsLive => _source is not null;

        internal void Publish(long revision)
        {
            if (_publish is not { } callback || _publishedRevision >= revision) { return; }
            // A callback can commit a newer revision. The outer delivery must not replay the older one afterwards.
            _publishedRevision = revision;
            callback();
        }

        public void Dispose()
        {
            TextDependencies? owner = _source;
            if (owner is null) { return; }
            _source = null;
            _publish = null;
            Apply = null;
            owner.Removed();
        }
    }
}
