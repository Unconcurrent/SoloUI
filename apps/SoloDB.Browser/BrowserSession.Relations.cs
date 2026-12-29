using SoloDatabase;
using SoloDatabase.Data.Sqlite;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;

namespace SoloDB.Browser;

internal sealed record Relation(string Name, string Target, bool Many, string OwnerPolicy = "Deletion", string TargetPolicy = "Restrict")
{
    internal string? FileColumn => Target switch
    {
        "SoloDBFileHeader" => "FileId",
        "SoloDBDirectoryHeader" => "DirectoryId",
        _ => null
    };
}

internal sealed partial class BrowserSession
{
    internal Task<Browse> FollowMany(string name, Relation relation, long id) => Invoke(() => Current.FollowMany(name, relation, id));

    private sealed partial class Runtime
    {
        private sealed record LinkRelation(string Name, string Owner, string Target, string Property,
            bool Many, string? FileColumn, string Table, string OwnerColumn, string TargetColumn);
        private sealed record RelatedLink(string Table, string OwnerColumn, string TargetColumn,
            long OwnerId, long TargetId);
        private sealed record FileSystemLink(string Owner, long OwnerId, string Property, string Kind,
            long? FileId, long? DirectoryId);

        private static Dictionary<string, Relation> ReadRelations(SqliteConnection connection, string name)
        {
            var relations = new Dictionary<string, Relation>(StringComparer.Ordinal);
            if (connection.QueryFirst<long>("SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE name='SoloDBRelation')") == 0)
                return relations;
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT PropertyName,Name,TargetCollection,RefKind,OnOwnerDelete,OnDelete " +
                "FROM SoloDBRelation WHERE OwnerCollection=@name";
            command.Parameters.AddWithValue("@name", name);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                relations.Add(reader.GetString(0), new(reader.GetString(1), reader.GetString(2),
                    reader.GetString(3) == "Many", reader.GetString(4), reader.GetString(5)));
            return relations;
        }

        // SQLite REPLACE deletes the old collection row before inserting its successor. Keep the
        // catalogued graph intact around that native insert so its FK-protected edges survive and
        // the normal INSERT event hooks still run. WriteLinks then applies any deliberate changes.
        private static long ReplacePreservingLinks(SqliteConnection connection, string collection, long id,
            Func<long> replace)
        {
            var links = ReadRelatedLinks(connection, collection, id);
            var files = ReadFileSystemLinks(connection, collection, id);
            var detached = new List<RelatedLink>(links.Length);
            try
            {
                foreach (var link in links)
                {
                    var table = QuoteSqlIdentifier(link.Table);
                    connection.Execute($"DELETE FROM {table} WHERE {link.OwnerColumn}=@owner AND {link.TargetColumn}=@target",
                        new { owner = link.OwnerId, target = link.TargetId });
                    detached.Add(link);
                }
                return replace();
            }
            finally
            {
                try
                {
                    foreach (var link in detached)
                    {
                        var table = QuoteSqlIdentifier(link.Table);
                        connection.Execute($"INSERT INTO {table}({link.OwnerColumn},{link.TargetColumn}) VALUES(@owner,@target)",
                            new { owner = link.OwnerId, target = link.TargetId });
                    }
                }
                finally { RestoreFileSystemLinks(connection, files); }
            }
        }

        private static LinkRelation[] ReadLinkRelations(SqliteConnection connection)
        {
            if (connection.QueryFirst<long>("SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE name='SoloDBRelation')") == 0)
                return [];
            var catalog = new List<(string Name, string Owner, string Target, string Property, bool Many)>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT Name,OwnerCollection,TargetCollection,PropertyName,RefKind FROM SoloDBRelation";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    catalog.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2),
                        reader.GetString(3), reader.GetString(4) == "Many"));
            }

            var relations = new List<LinkRelation>(catalog.Count);
            foreach (var (name, owner, target, property, many) in catalog)
            {
                var relation = new Relation(name, target, many);
                var layout = LinkLayout(connection, owner, relation);
                string table = LinkTableName(connection, owner, relation);
                if (connection.QueryFirst<long>("SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type='table' AND name=@table)",
                    new { table }) == 0) continue;
                relations.Add(new(name, owner, target, property, many, relation.FileColumn,
                    table, layout.Owner, layout.Target));
            }
            return relations.ToArray();
        }

        private static RelatedLink[] ReadRelatedLinks(SqliteConnection connection, string collection, long id)
        {
            var links = new Dictionary<(string Table, string OwnerColumn, string TargetColumn, long Owner, long Target), RelatedLink>();
            foreach (var relation in ReadLinkRelations(connection))
            {
                if (relation.FileColumn != null) continue;
                if (relation.Owner == collection)
                    Read(relation, relation.OwnerColumn);

                void Read(LinkRelation link, string column)
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = $"SELECT {link.OwnerColumn},{link.TargetColumn} FROM {QuoteSqlIdentifier(link.Table)} " +
                        $"WHERE {column}=@id";
                    command.Parameters.AddWithValue("@id", id);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        long owner = reader.GetInt64(0), target = reader.GetInt64(1);
                        links.TryAdd((link.Table, link.OwnerColumn, link.TargetColumn, owner, target),
                            new(link.Table, link.OwnerColumn, link.TargetColumn, owner, target));
                    }
                }
            }
            return links.Values.ToArray();
        }

        private static FileSystemLink[] ReadFileSystemLinks(SqliteConnection connection, string collection, long id)
        {
            if (connection.QueryFirst<long>("SELECT EXISTS(SELECT 1 FROM sqlite_schema " +
                "WHERE type='table' AND name='SoloDBFileSystemReference')") == 0)
                return [];
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT OwnerCollection,OwnerId,Property,RefKind,FileId,DirectoryId " +
                "FROM SoloDBFileSystemReference WHERE OwnerCollection=@collection AND OwnerId=@id";
            command.Parameters.AddWithValue("@collection", collection);
            command.Parameters.AddWithValue("@id", id);
            using var reader = command.ExecuteReader();
            var result = new List<FileSystemLink>();
            while (reader.Read())
                result.Add(new(reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetInt64(5)));
            return result.ToArray();
        }

        private static void RestoreFileSystemLinks(SqliteConnection connection, FileSystemLink[] links)
        {
            foreach (var link in links)
            {
                const string exact = "OwnerCollection=@owner AND OwnerId=@id AND Property=@property AND RefKind=@kind " +
                    "AND FileId IS @file AND DirectoryId IS @directory";
                var parameters = new
                {
                    owner = link.Owner,
                    id = link.OwnerId,
                    property = link.Property,
                    kind = link.Kind,
                    file = link.FileId,
                    directory = link.DirectoryId
                };
                if (connection.QueryFirst<long>($"SELECT EXISTS(SELECT 1 FROM SoloDBFileSystemReference WHERE {exact})", parameters) != 0)
                    continue;
                if (link.Kind == "Single" && connection.QueryFirst<long>(
                    "SELECT EXISTS(SELECT 1 FROM SoloDBFileSystemReference WHERE OwnerCollection=@owner AND OwnerId=@id " +
                    "AND Property=@property AND RefKind='Single')", parameters) != 0)
                    continue;
                connection.Execute("INSERT INTO SoloDBFileSystemReference" +
                    "(OwnerCollection,OwnerId,Property,RefKind,FileId,DirectoryId) " +
                    "VALUES(@owner,@id,@property,@kind,@file,@directory)", parameters);
            }
        }

        internal Browse FollowMany(string name, Relation relation, long id)
        {
            using var connection = Database.Connection.Borrow();
            var (table, owner, target, _) = LinkLayout(connection, name, relation);
            return new(relation.Target, $"Id IN (SELECT {target} FROM {table} WHERE {owner} = {id})");
        }

        // JsonValue has no CLR reference members. Keep catalogue links consistent with the final JSON,
        // including changes made inside a callback, on the very same transaction as the document.
        private static void SyncReferences(SqliteConnection connection, string name, long id,
            IReadOnlyDictionary<string, Relation> relations)
        {
            foreach (var (field, relation) in relations)
            {
                if (relation.Many) continue;
                var owner = QuoteSqlIdentifier(name);
                var args = new { name, field, id, path = PathOf(field) };
                var target = $"(SELECT NULLIF(jsonb_extract(Value,@path),0) FROM {owner} WHERE Id=@id)";
                var select = $" FROM (SELECT {target} AS ref) WHERE ref IS NOT NULL";
                if (relation.FileColumn is { } column)
                {
                    const string key = "OwnerCollection=@name AND OwnerId=@id AND Property=@field AND RefKind='Single'";
                    connection.Execute($"DELETE FROM SoloDBFileSystemReference WHERE {key} AND {column} IS NOT {target}", args);
                    select += $" AND NOT EXISTS (SELECT 1 FROM SoloDBFileSystemReference WHERE {key})";
                    connection.Execute($"INSERT INTO SoloDBFileSystemReference(OwnerCollection,OwnerId,Property,RefKind,{column}) " +
                        "SELECT @name,@id,@field,'Single',ref" + select, args);
                }
                else
                {
                    var table = QuoteSqlIdentifier("SoloDBRelLink_" + relation.Name);
                    connection.Execute($"DELETE FROM {table} WHERE SourceId=@id AND TargetId IS NOT {target}", args);
                    select += $" AND NOT EXISTS (SELECT 1 FROM {table} WHERE SourceId=@id)";
                    connection.Execute($"INSERT INTO {table}(SourceId,TargetId) SELECT @id,ref" + select, args);
                }
            }
        }

        internal int Delete(string name, Document document, DeletionReview review) =>
            Transaction(false, operation => ((ISoloDB)Database).WithTransaction(operation), (ISoloDB transaction) =>
            {
                var collection = transaction.GetUntypedCollection(name);
                using var connection = collection.GetInternalConnection();
                if (connection.QueryFirst<long>($"SELECT count(*) FROM {QuoteSqlIdentifier(name)} WHERE Id=@Id AND json(Value)=@Original",
                    new { document.Id, document.Original }) != 1)
                    throw new InvalidOperationException("Document changed. Refresh before deleting.");
                var current = DeletionPlan(connection, new(name, document.Id));
                if (current.Blocked || !current.Entries.SequenceEqual(review.Entries))
                    throw new InvalidOperationException("The affected relationships changed. Review the deletion again.");
                int deleted = DeleteRow(transaction, name, document.Id);
                foreach (var entry in current.Entries)
                {
                    var sql = $"SELECT EXISTS(SELECT 1 FROM {QuoteSqlIdentifier(entry.Row.Name)} WHERE Id=@Id)";
                    bool exists = connection.QueryFirst<long>(sql, new { entry.Row.Id }) != 0;
                    if (exists == entry.Delete)
                        throw new InvalidOperationException($"Unexpected deletion outcome for {entry.Title}. Changes rolled back.");
                }
                return deleted;
            });
    }
}
