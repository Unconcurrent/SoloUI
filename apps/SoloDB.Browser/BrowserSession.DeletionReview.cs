using SoloDatabase.Data.Sqlite;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;

namespace SoloDB.Browser;

internal readonly record struct DocumentId(string Name, long Id);
internal sealed record DeletionEntry(DocumentId Row, string Title, bool Delete, string Effect);
internal sealed record DeletionReview(DeletionEntry[] Entries, bool Blocked)
{
    internal int Count => Entries.Count(e => e.Delete);
    internal string Outcome => string.Join("   ", Entries.Select(e => $"{(e.Delete ? "Deleted" : "Kept")} {e.Title}"));
}

internal sealed partial class BrowserSession
{
    internal Task<DeletionReview> PreviewDelete(string name, long id) => Invoke(() =>
    {
        using var db = Current.Database.Connection.Borrow();
        return Current.DeletionPlan(db, new(name, id));
    });

    internal Task Delete(string name, Document document, DeletionReview review) =>
        Invoke(() => Current.Delete(name, document, review));

    private sealed record DeletionLink(DocumentId Owner, string Field, Relation Relation, DocumentId Target);

    private sealed partial class Runtime
    {
        // Traverse only the affected graph. A trial delete would invoke application handlers
        // before the user has made a decision, even if we rolled back the transaction.
        internal DeletionReview DeletionPlan(SqliteConnection db, DocumentId root)
        {
            var deleted = new HashSet<DocumentId> { root };
            var links = new HashSet<DeletionLink>();
            var candidates = new HashSet<DocumentId>();
            var pending = new Queue<DocumentId>();
            var owners = new Dictionary<DocumentId, DeletionLink[]>();
            DeletionLink[] Parents(DocumentId row) =>
                owners.TryGetValue(row, out var cached) ? cached : owners[row] = Incoming(db, row).ToArray();

            if (db.QueryFirst<long>("SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE name='SoloDBRelation')") != 0)
                pending.Enqueue(root);
            while (pending.Count > 0)
            {
                while (pending.TryDequeue(out var row))
                {
                    foreach (var link in Parents(row))
                    {
                        links.Add(link);
                        if (link.Relation.TargetPolicy == "Cascade" && deleted.Add(link.Owner)) pending.Enqueue(link.Owner);
                    }
                    foreach (var (field, relation) in ReadRelations(db, row.Name))
                    {
                        foreach (var id in LinkIds(db, row.Name, row.Id, field, relation))
                        {
                            var target = new DocumentId(relation.Target, id);
                            links.Add(new(row, field, relation, target));
                            if (relation.FileColumn == null && relation.OwnerPolicy == "Deletion") candidates.Add(target);
                        }
                    }
                }
                // A former shared target may lose its last owner in a later wave.
                foreach (var row in candidates)
                    if (!deleted.Contains(row) && Parents(row).All(p => deleted.Contains(p.Owner)) && deleted.Add(row))
                        pending.Enqueue(row);
            }

            return DescribeDeletion(db, root, deleted, links);
        }

        private DeletionReview DescribeDeletion(SqliteConnection db, DocumentId root,
            HashSet<DocumentId> deleted, HashSet<DeletionLink> links)
        {
            var reasons = new Dictionary<DocumentId, List<string>> { [root] = ["Delete the selected document."] };
            bool blocked = false;
            foreach (var link in links)
            {
                bool cascade = deleted.Contains(link.Target) && link.Relation.TargetPolicy == "Cascade";
                bool outgoing = !cascade && deleted.Contains(link.Owner);
                var other = outgoing ? link.Target : link.Owner;
                var via = $"{link.Owner.Name}.{link.Field}";
                var policy = outgoing ? link.Relation.OwnerPolicy : link.Relation.TargetPolicy;
                string effect;
                if (link.Relation.FileColumn != null) effect = "Keep the stored entry and remove the link.";
                else if (policy == "Restrict")
                {
                    blocked = true;
                    effect = "Deletion restricted. Unlink first.";
                }
                else if (deleted.Contains(other)) effect = outgoing ? "Delete dependent document." : "Delete owner by cascade.";
                else if (policy == "Deletion") effect = "Keep shared document. Another owner still links to it.";
                else effect = "Keep document and remove the link.";
                if (!reasons.TryGetValue(other, out var list)) reasons.Add(other, list = []);
                list.Add($"{via}   {effect}");
            }

            foreach (var row in deleted)
                reasons.TryAdd(row, ["Delete dependent document."]);
            var titles = new Dictionary<DocumentId, string>();
            foreach (var group in reasons.Keys.GroupBy(k => k.Name))
            {
                var relation = new Relation("", group.Key, false);
                string label = relation.FileColumn switch { "FileId" => "File", "DirectoryId" => "Folder", _ => group.Key };
                foreach (var ids in group.Select(k => k.Id).Chunk(200))
                    foreach (var item in ReadTargets(db, relation, ids, "", 0))
                        titles.Add(new(group.Key, item.Id), $"{label}   {item.Title}");
            }
            var entries = reasons.Select(pair => new DeletionEntry(pair.Key, titles[pair.Key], deleted.Contains(pair.Key),
                string.Join("\n", pair.Value.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))))
                .OrderBy(e => e.Row == root ? 0 : e.Delete ? 1 : 2)
                .ThenBy(e => e.Row.Name, StringComparer.Ordinal).ThenBy(e => e.Row.Id).ToArray();
            return new(entries, blocked);
        }
    }
}
