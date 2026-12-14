using System.Drawing;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserDescriptions
{
    private const int _recordPage = 64;
    private readonly HashSet<long> _wanted = new(_recordPage + 20);

    private void RefreshRecords(Node owner, ControlDescription description, int offset,
        List<Projection> updates, List<int> removed)
    {
        var records = description.Records;
        if (!ReferenceEquals(owner.RecordSource, records?.SourceIdentity) || owner.RecordVersion != (records?.Version ?? 0))
        {
            owner.RecordSource = records?.SourceIdentity;
            owner.RecordVersion = records?.Version ?? 0;
            owner.RecordEpoch++;
            owner.ExplicitPage = false;
        }
        var wanted = _wanted;
        wanted.Clear();
        if (records is { Count: > 0 })
        {
            // The current viewport and keyboard focus pick a bounded window through the source's own index.
            var bounds = RectangleF.Intersect(description.Bounds, new(PointF.Empty, _surface.ClientSize));
            var hit = records.HitTest(new(bounds.Left + bounds.Width / 2, bounds.Top + Math.Min(1, bounds.Height / 2)));
            if (hit != owner.TopKey) { owner.ExplicitPage = false; owner.TopKey = hit; }
            int start = !owner.ExplicitPage && hit is { } top ? records.IndexOfKey(top) : owner.Start;
            if (!owner.ExplicitPage && records.FocusedKey is { } focused)
            {
                int focus = records.IndexOfKey(focused);
                if (focus < start || focus >= (long)start + _recordPage) { start = Math.Max(0, focus - _recordPage / 2); }
            }
            owner.Start = Math.Clamp(start, 0, Math.Max(0, records.Count - 1));
            int end = (int)Math.Min(records.Count, (long)owner.Start + _recordPage);
            for (int index = owner.Start; index < end; index++) { wanted.Add(records.GetKey(index)); }
            Span<long> selected = stackalloc long[20];
            int read = records.ReadSelectedKeys(selected);
            foreach (long key in selected[..read]) { wanted.Add(key); }
        }
        foreach (var pair in owner.Records)
        {
            if (!wanted.Contains(pair.Key) || pair.Value.RecordEpoch != owner.RecordEpoch)
            { Remove(pair.Value, removed); owner.Records.Remove(pair.Key); }
        }
        if (records is null) { return; }
        foreach (long key in wanted)
        {
            if (!owner.Records.TryGetValue(key, out var node))
            {
                node = new Node(++_nextId, owner.Control, owner.Attachment)
                { Key = key, Source = records.SourceIdentity, Version = records.Version, RecordEpoch = owner.RecordEpoch };
                owner.Records.Add(key, node);
                _nodes.Add(node.Id, node);
            }
            int index = records.IndexOfKey(key);
            Publish(node, records.Describe(key), owner.Id, (long)offset + index, index, records.Count, updates);
        }
    }

    internal bool Page(int id, int start)
    {
        if (_disposed || !_nodes.TryGetValue(id, out var node) || !Alive(node) || node.Key.HasValue ||
            node.Control.Describe().Records is not { } records || start < 0 || start >= records.Count) { return false; }
        node.Start = start;
        node.ExplicitPage = true;
        // A page request is semantic navigation, not selection, focus or realization.
        var updates = new List<Projection>();
        var removed = new List<int>();
        RefreshRecords(node, node.Control.Describe(), node.Control.Children.Length, updates, removed);
        BrowserInterop.Descriptions(_surface.Id, Serialize(updates, removed));
        return true;
    }

}
