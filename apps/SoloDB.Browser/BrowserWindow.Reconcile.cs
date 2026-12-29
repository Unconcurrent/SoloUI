using System.Text.Json.Nodes;

namespace SoloDB.Browser;

internal sealed partial class DocumentDraft
{
    internal DocumentDraft Rebase(Document current, Dictionary<string, LinkEdit> links)
    {
        var result = new DocumentDraft(Query, current, Contract);
        Apply(Original!.Values, Data, result.Data);
        foreach (var (key, link) in Links)
        {
            var latest = links[key];
            var chosen = link.Current;
            if (link.Relation.Many)
            {
                var removed = link.Original.Select(t => t.Id).Except(chosen.Select(t => t.Id)).ToHashSet();
                var added = chosen.ExceptBy(link.Original.Select(t => t.Id), t => t.Id);
                chosen = latest.Current.Where(t => !removed.Contains(t.Id)).UnionBy(added, t => t.Id).ToArray();
            }
            result.Links[key] = latest with { Current = chosen };
        }
        result.LastEdit = LastEdit;
        result.Open(Path);
        return result;
    }

    private static void Apply(JsonObject before, JsonObject local, JsonObject latest)
    {
        foreach (var key in before.Select(p => p.Key).Union(local.Select(p => p.Key)))
        {
            if (Same(before, local, key)) continue;
            if (!local.ContainsKey(key)) latest.Remove(key);
            else if (before[key] is JsonObject a && local[key] is JsonObject b && latest[key] is JsonObject c) Apply(a, b, c);
            else latest[key] = local[key]?.DeepClone();
        }
    }
}

internal sealed partial class BrowserWindow
{
    private async Task CompareLatest((string Name, long? Id) key, DocumentDraft draft, int revision)
    {
        try
        {
            var page = await _session.ReadCollection(new(key.Name, $"Id = {key.Id}"));
            if (revision != _reviewRevision) return;
            if (page.Rows.FirstOrDefault() is not { } latest)
            {
                _changes.Text = "This row was deleted. Copy the draft values before discarding.\n\n" + _changes.Text;
                return;
            }
            var links = new Dictionary<string, LinkEdit>();
            bool changed = latest.Original != draft.Original!.Original;
            foreach (var (field, link) in draft.Links)
            {
                var actual = await _session.Links(key.Name, key.Id, field, link.Relation);
                if (revision != _reviewRevision) return;
                links[field] = actual;
                changed |= !actual.Current.Select(t => t.Id).SequenceEqual(link.Original.Select(t => t.Id));
            }
            if (!changed) return;
            var next = draft.Rebase(latest, links);
            _rebased = next;
            _commitAll.Enabled = false;
            _commitAll.ToolTipText = "Reconcile this draft or discard it before committing.";
            _changes.Text = "Database changed. Reconcile keeps the proposed values in your draft.\n" +
                "Conflicts and changed arrays use your edits. Nothing is written until you commit.\n\n" +
                string.Join("\n\n", next.Review()) + "\n\nWhen editing began\n" + _changes.Text;
            _merge.Enabled = draft.Errors.Count == 0;
        }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            if (revision == _reviewRevision) SetStatus(error.Message);
        }
    }

    private void ReviewConflict(DocumentConflict conflict)
    {
        _workspaceTabs.SelectedIndex = 5;
        ShowDrafts();
        int index = Array.FindIndex(_pendingKeys, k => k.Name == conflict.Collection && k.Id == conflict.RowId);
        if (index >= 0) _pending.Select(index);
        SetStatus(conflict.Message);
    }

    private async Task Reconcile()
    {
        if (_rebased == null || (uint)_pending.FocusedIndex >= _pendingKeys.Length) return;
        var key = _pendingKeys[_pending.FocusedIndex];
        var proposal = _rebased;
        if (proposal.Dirty) _drafts[key] = proposal;
        else _drafts.Remove(key);
        _merge.Enabled = false;
        await Reload();
        ShowDrafts();
        int index = Array.IndexOf(_pendingKeys, key);
        if (index >= 0) _pending.Select(index);
        SetStatus(proposal.Dirty ? "Draft reconciled. Edit it or commit the reviewed changes." : "This row already matches your draft.");
    }
}
