using SoloDatabase;

namespace SoloDB.Browser;

internal sealed class DocumentConflict(string collection, long rowId, string reason) : InvalidOperationException(reason)
{
    internal string Collection { get; } = collection;
    internal long RowId { get; } = rowId;
}

internal sealed record DocumentEdit(Browse Query, Document? Original, IReadOnlyDictionary<string, string> Changes)
{
    internal System.Text.Json.Nodes.JsonObject? Body { get; init; }
    internal Dictionary<string, LinkEdit> Links { get; init; } = [];
}
internal sealed record FileImport(string Source, string Directory, long DirectoryId, long Length, DateTime Modified)
{
    internal string Destination => Directory.TrimEnd('/') + "/" + Path.GetFileName(Source);
}

internal sealed partial class BrowserSession
{
    internal Task<FileImport> PrepareImport(string source, string directory) => Invoke(() =>
    {
        var folder = Current.Database.FileSystem.GetDirAt(directory);
        var file = new FileInfo(source);
        return new FileImport(source, folder.FullPath, folder.Id, file.Length, file.LastWriteTimeUtc);
    });

    internal Task<FileImport[]> ResolveImports(FileImport[] files) => Invoke(() =>
    {
        using var db = Current.Database.Connection.Borrow();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT FullPath FROM SoloDBDirectoryHeader WHERE Id=@id";
        var id = command.Parameters.AddWithValue("@id", 0L);
        return files.Select(file =>
        {
            id.Value = file.DirectoryId;
            return command.ExecuteScalar() is string path ? file with { Directory = path } : file;
        }).ToArray();
    });

    internal Task<long[]> Commit(DocumentEdit[] documents, FileImport[] files) => Invoke(() => Current.Commit(documents, files));
    internal Task Export(string path, string destination) => Invoke(() => Current.Export(path, destination));

    private sealed partial class Runtime
    {
        internal long[] Commit(DocumentEdit[] documents, FileImport[] files) =>
            Transaction(false, run => ((ISoloDB)Database).WithTransaction(run), (ISoloDB tx) =>
            {
                var ids = new long[documents.Length];
                var previousGraphs = new HashSet<GraphNode>[documents.Length];
                for (int i = 0; i < ids.Length; i++)
                {
                    var edit = documents[i];
                    using var connection = tx.GetUntypedCollection(edit.Query.Name).GetInternalConnection();
                    ids[i] = Save(connection, edit, out previousGraphs[i]);
                }
                for (int i = 0; i < ids.Length; i++)
                {
                    var edit = documents[i];
                    using var connection = tx.GetUntypedCollection(edit.Query.Name).GetInternalConnection();
                    if (ReadGraphLinks(connection, edit.Query.Name, ids[i]).Except(previousGraphs[i]).Any())
                        ValidateRelationGraph(connection, edit.Query.Name, ids[i]);
                }
                foreach (var file in files)
                {
                    if (tx.FileSystem.TryGetDirAt(file.Directory)?.Value.Id != file.DirectoryId)
                        throw new IOException($"The import directory {file.Directory} moved or was deleted. Review {file.Destination}.");
                    using var source = File.OpenRead(file.Source);
                    if (source.Length != file.Length || File.GetLastWriteTimeUtc(file.Source) != file.Modified)
                        throw new IOException($"File changed after selection. Choose {file.Source} again.");
                    if (tx.FileSystem.TryGetAt(file.Destination) != null)
                        throw new IOException($"File already exists at {file.Destination}.");
                    using var target = tx.FileSystem.OpenOrCreateAt(file.Destination);
                    source.CopyTo(target);
                }
                return ids;
            });

        internal bool Export(string path, string destination)
        {
            using var source = Database.FileSystem.OpenAt(path);
            string partial = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                using (var output = File.Open(partial, FileMode.CreateNew, FileAccess.Write)) source.CopyTo(output);
                File.Move(partial, destination, overwrite: true);
                return true;
            }
            finally { File.Delete(partial); }
        }
    }
}
