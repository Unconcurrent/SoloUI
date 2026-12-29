using Collection = SoloDatabase.ISoloDBCollection<SoloDatabase.JsonSerializator.JsonValue>;
using Database = SoloDatabase.ISoloDB;
using Files = SoloDatabase.IFileSystem;

namespace SoloDB.Browser;

// Signatures describe the JavaScript representation. The member names come from the CLR interfaces.
internal static class ScriptBindings
{
    private enum Adapter { Collection, Selector, Mutation, Event, Database, Files }
    private sealed record Member(Adapter Adapter, string Name, string Signature);
    private const string _key = "(id: CollectionId<T>)";
    private const string _itemHandler = "(handler: (ctx: ISoloDBItemEventContext<T>) => SoloDBEventsResult | void): void;";
    private const string _updateHandler = "(handler: (ctx: ISoloDBUpdatingEventContext<T>) => SoloDBEventsResult | void): void;";

    private static readonly Member[] _members =
    [
        new(Adapter.Collection, nameof(Collection.Insert), "(item: InsertInput<T>): bigint;"),
        new(Adapter.Collection, nameof(Collection.InsertOrReplace), "(item: InsertInput<T>): bigint;"),
        new(Adapter.Collection, nameof(Collection.GetById), _key + ": T;"),
        new(Adapter.Collection, nameof(Collection.TryGetById), _key + ": T | null;"),
        new(Adapter.Collection, nameof(Collection.InsertBatch), "(items: InsertInput<T>[]): bigint[];"),
        new(Adapter.Collection, nameof(Collection.InsertOrReplaceBatch), "(items: InsertInput<T>[]): bigint[];"),
        new(Adapter.Collection, nameof(Collection.Update), "(item: T): void;"),
        new(Adapter.Collection, nameof(Collection.Delete), _key + ": number;"),
        new(Adapter.Mutation, nameof(Collection.DeleteMany), "(filter: (item:T) => boolean): number;"),
        new(Adapter.Mutation, nameof(Collection.DeleteOne), "(filter: (item:T) => boolean): number;"),
        new(Adapter.Mutation, nameof(Collection.ReplaceMany), "(filter: (item:T) => boolean, item:T): number;"),
        new(Adapter.Mutation, nameof(Collection.ReplaceOne), "(filter: (item:T) => boolean, item:T): number;"),
        new(Adapter.Mutation, nameof(Collection.UpdateMany), "(filter: (item:T) => boolean, ...transform: ((item:T) => void)[]): number;"),
        new(Adapter.Collection, nameof(Collection.ListSearchIndexes), "(): SearchIndexInfo[];"),
        new(Adapter.Collection, nameof(Collection.VerifySearchIndex), "(name:string): SearchVerification;"),
        new(Adapter.Selector, nameof(Collection.EnsureIndex), "<R>(field:(item:T)=>R):number;"),
        new(Adapter.Selector, nameof(Collection.EnsureUniqueAndIndex), "<R>(field:(item:T)=>R):number;"),
        new(Adapter.Selector, nameof(Collection.DropIndexIfExists), "<R>(field:(item:T)=>R):number;"),
        new(Adapter.Collection, nameof(Collection.EnsureAddedAttributeIndexes), "():void;"),
        new(Adapter.Collection, nameof(Collection.RebuildSearchIndex), "(name: string): void;"),
        new(Adapter.Collection, nameof(Collection.DropSearchIndexIfExists), "(name: string): boolean;"),
        new(Adapter.Collection, nameof(Collection.OptimizeSearchIndex), "(name: string): void;"),
        new(Adapter.Event, nameof(Collection.OnInserting), _itemHandler),
        new(Adapter.Event, nameof(Collection.OnInserted), _itemHandler),
        new(Adapter.Event, nameof(Collection.OnUpdating), _updateHandler),
        new(Adapter.Event, nameof(Collection.OnUpdated), _updateHandler),
        new(Adapter.Event, nameof(Collection.OnDeleting), _itemHandler),
        new(Adapter.Event, nameof(Collection.OnDeleted), _itemHandler),
        new(Adapter.Database, nameof(Database.Optimize), "(): void;"),
        new(Adapter.Database, nameof(Database.CollectionExists), "(name:string): boolean;"),
        new(Adapter.Database, nameof(Database.DropCollection), "(name:string):void;"),
        new(Adapter.Database, nameof(Database.DropCollectionIfExists), "(name:string):boolean;"),
        new(Adapter.Files, nameof(Files.Exists), "(path: string): boolean;"),
        new(Adapter.Files, nameof(Files.TryGetAt), "(path: string): SoloDBFileHeader | null;"),
        new(Adapter.Files, nameof(Files.GetAt), "(path: string): SoloDBFileHeader;"),
        new(Adapter.Files, nameof(Files.TryGetDirAt), "(path: string): SoloDBDirectoryHeader | null;"),
        new(Adapter.Files, nameof(Files.GetDirAt), "(path: string): SoloDBDirectoryHeader;"),
        new(Adapter.Files, nameof(Files.GetOrCreateAt), "(path: string): SoloDBFileHeader;"),
        new(Adapter.Files, nameof(Files.GetOrCreateDirAt), "(path: string): SoloDBDirectoryHeader;"),
        new(Adapter.Files, nameof(Files.ListFilesAt), "(path: string): SoloDBFileHeader[];"),
        new(Adapter.Files, nameof(Files.ListDirectoriesAt), "(path: string): SoloDBDirectoryHeader[];"),
        new(Adapter.Files, nameof(Files.ReadAt), "(path: string, offset: bigint, len: number): Uint8Array;"),
        new(Adapter.Files, nameof(Files.WriteAt), "(path: string, offset: bigint, data: Uint8Array, createIfInexistent?: boolean): void;"),
        new(Adapter.Files, nameof(Files.DeleteFileAt), "(path: string): boolean;"),
        new(Adapter.Files, nameof(Files.DeleteDirAt), "(path: string): boolean;"),
        new(Adapter.Files, nameof(Files.MoveFile), "(from: string, toPath: string): void;"),
        new(Adapter.Files, nameof(Files.MoveReplaceFile), "(from: string, toPath: string): void;"),
        new(Adapter.Files, nameof(Files.MoveDirectory), "(from: string, toPath: string): void;"),
        new(Adapter.Files, nameof(Files.SetMetadata), "(path: string, key: string, value: string): void;"),
        new(Adapter.Files, nameof(Files.DeleteMetadata), "(path: string, key: string): void;"),
        new(Adapter.Files, nameof(Files.SetDirectoryMetadata), "(path: string, key: string, value: string): void;"),
        new(Adapter.Files, nameof(Files.DeleteDirectoryMetadata), "(path: string, key: string): void;"),
    ];

    private static string Help(Member member) => member.Name switch
    {
        nameof(Collection.Insert) => "Insert a document and return its generated row ID.",
        nameof(Collection.GetById) => "Read by { RowId: 1n } or { TypedId: key }. Throws if missing.",
        nameof(Collection.TryGetById) => "Read by { RowId: 1n } or { TypedId: key }. Returns null if absent.",
        nameof(Collection.Update) => "Write the document back to the row identified by its ID.",
        nameof(Collection.Delete) => "Delete by { RowId: 1n } or { TypedId: key }. Returns the affected count.",
        nameof(Collection.EnsureIndex) => "Create an index on the selected field if absent.",
        nameof(Collection.EnsureUniqueAndIndex) => "Create a unique index on the selected field.",
        nameof(Collection.DropIndexIfExists) => "Remove the index for this field selector if present.",
        _ when member.Adapter == Adapter.Event =>
            "Register a handler until removed or the database closes. Use ctx for the event transaction.",
        nameof(Collection.InsertOrReplace) => "Insert the item or replace the document with the same ID.",
        nameof(Collection.InsertBatch) => "Insert the supplied documents together and return their row IDs.",
        nameof(Collection.InsertOrReplaceBatch) => "Insert or replace the batch and return the row IDs.",
        nameof(Collection.DeleteMany) => "Delete every matching document and return the count.",
        nameof(Collection.DeleteOne) => "Delete the first matching document.",
        nameof(Collection.ReplaceMany) => "Replace every document that matches the filter.",
        nameof(Collection.ReplaceOne) => "Replace the first document that matches the filter.",
        nameof(Collection.UpdateMany) => "Apply the transformations to each matching document and write back the changes.",
        nameof(Collection.ListSearchIndexes) => "Inspect full-text index names, tokenizers and fields.",
        nameof(Collection.VerifySearchIndex) => "Check the named full-text index and return any findings.",
        nameof(Collection.RebuildSearchIndex) => "Rebuild the named index from the stored documents.",
        nameof(Collection.DropSearchIndexIfExists) => "Remove the named search index without deleting documents.",
        nameof(Collection.OptimizeSearchIndex) => "Merge segments of the named full-text index.",
        nameof(Collection.EnsureAddedAttributeIndexes) => "Apply the index attributes available on the runtime collection type.",
        nameof(Database.Optimize) => "Ask SoloDB to optimize the open database.",
        nameof(Database.CollectionExists) => "Test whether the named collection exists.",
        nameof(Database.DropCollection) => "Delete the named collection and its documents.",
        nameof(Database.DropCollectionIfExists) => "Delete the collection if present and report whether it existed.",
        nameof(Files.WriteAt) => "Write bytes to a file in this database starting at the given offset.",
        nameof(Files.ReadAt) => "Read up to len bytes starting at the given offset.",
        nameof(Files.DeleteFileAt) => "Delete the stored file at this path.",
        nameof(Files.DeleteDirAt) => "Delete the stored directory at this path.",
        nameof(Files.GetOrCreateAt) => "Open the stored file or create it if absent.",
        nameof(Files.GetOrCreateDirAt) => "Open the stored directory or create it if absent.",
        nameof(Files.SetMetadata) or nameof(Files.SetDirectoryMetadata) => "Set a metadata entry on the selected path.",
        nameof(Files.DeleteMetadata) or nameof(Files.DeleteDirectoryMetadata) => "Remove the named metadata entry.",
        nameof(Files.ListDirectoriesAt) or nameof(Files.ListFilesAt) => "List entries under the specified database folder.",
        nameof(Files.MoveFile) or nameof(Files.MoveDirectory) => "Move the entry to a new path in the database.",
        nameof(Files.MoveReplaceFile) => "Move a file and overwrite the destination if present.",
        nameof(Files.Exists) => "Test whether a file exists at the given database path.",
        _ => "Read the stored header and metadata for the given database path."
    };

    internal static string Declarations => string.Join("\n", _members.GroupBy(member => member.Adapter switch
    {
        Adapter.Database => nameof(SoloDatabase.ISoloDB),
        Adapter.Files => nameof(SoloDatabase.IFileSystem),
        _ => "ISoloDBCollection<T>"
    }).Select(group => $"interface {group.Key} {{\n" +
        string.Join("\n", group.Select(member => $"    /** {Help(member)} */\n    {member.Name}{member.Signature}")) + "\n}"));

    internal static string Proxies => "const __bindings = {" + string.Join(",", _members.GroupBy(member => member.Adapter)
        .Select(group => group.Key + ":" + JsonOutput.Strings(group.Select(member => member.Name)))) + "};\n";
}
