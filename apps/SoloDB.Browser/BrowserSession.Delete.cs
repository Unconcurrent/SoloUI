using SoloDatabase;
using SoloDatabase.Data.Sqlite;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        // SoloDB dispatches incoming policies for every collection. For a JsonValue
        // owner with no incoming relations its public Delete skips outgoing links.
        private static int DeleteRow(ISoloDB tx, string name, long id)
        {
            var collection = tx.GetUntypedCollection(name);
            using var db = collection.GetInternalConnection();
            var relations = ReadRelations(db, name);
            if (relations.Count == 0) return collection.Delete(id);
            if (relations.Values.Any(r => r.FileColumn != null))
                db.Execute("DELETE FROM SoloDBFileSystemReference WHERE OwnerCollection=@name AND OwnerId=@id", new { name, id });
            if (db.QueryFirst<long>("SELECT EXISTS(SELECT 1 FROM SoloDBRelation WHERE TargetCollection=@name)", new { name }) != 0)
                return collection.Delete(id);
            var candidates = new HashSet<(string Name, long Id)>();
            foreach (var (field, relation) in relations)
            {
                if (relation.FileColumn != null) continue;
                var items = LinkIds(db, name, id, field, relation);
                if (items.Length == 0) continue;
                if (relation.OwnerPolicy == "Restrict")
                    throw new InvalidOperationException($"Unlink {name}.{field} before deleting this document.");
                if (relation.OwnerPolicy == "Deletion")
                    foreach (var target in items) candidates.Add((relation.Target, target));
                var layout = LinkLayout(db, name, relation);
                db.Execute($"DELETE FROM {layout.Table} WHERE {layout.Owner}=@id", new { id });
            }
            // The targets have incoming declarations, so SoloDB handles their
            // restrictions, cascades and outgoing relationships in this transaction.
            while (candidates.RemoveWhere(item =>
            {
                if (HasOwners(db, item.Name, item.Id)) return false;
                tx.GetUntypedCollection(item.Name).Delete(item.Id);
                return true;
            }) > 0) { }
            return collection.Delete(id);
        }

        private static bool HasOwners(SqliteConnection db, string target, long id) =>
            Incoming(db, new(target, id)).Any();

        private static IEnumerable<DeletionLink> Incoming(SqliteConnection db, DocumentId target)
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT OwnerCollection,PropertyName,Name,RefKind,OnOwnerDelete,OnDelete " +
                "FROM SoloDBRelation WHERE TargetCollection=@target";
            command.Parameters.AddWithValue("@target", target.Name);
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                var owner = rows.GetString(0);
                var relation = new Relation(rows.GetString(2), target.Name, rows.GetString(3) == "Many",
                    rows.GetString(4), rows.GetString(5));
                var layout = LinkLayout(db, owner, relation);
                using var ids = db.CreateCommand();
                ids.CommandText = $"SELECT {layout.Owner} FROM {layout.Table} WHERE {layout.Target}=@id";
                ids.Parameters.AddWithValue("@id", target.Id);
                using var reader = ids.ExecuteReader();
                while (reader.Read())
                    yield return new(new(owner, reader.GetInt64(0)), rows.GetString(1), relation, target);
            }
        }
    }
}
