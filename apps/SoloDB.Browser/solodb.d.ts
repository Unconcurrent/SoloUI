const documentKey: unique symbol;
interface Keyed<K extends string> { readonly [documentKey]?: K }
type CollectionKey<T> = typeof documentKey extends keyof T ? T extends Keyed<infer K> ? T[K & keyof T] : never : never;
type CollectionId<T> = { RowId: bigint } | { TypedId: CollectionKey<T> } |
    (bigint extends CollectionKey<T> ? never : bigint | CollectionKey<T>);
type InsertInput<T> = T extends readonly unknown[] ? T :
    T extends Keyed<infer K> ? Partial<T> & Pick<T, K & keyof T> :
    T extends { Id: infer K } ? Partial<T> & (K extends bigint ? {} : { Id: K }) :
    T extends object ? Partial<T> : T;
type EventItem<T> = T extends { Id: bigint } ? Omit<T, "Id"> & { Id?: bigint } : T;
interface DBRef<T, K = bigint> {
    readonly Id: bigint;
    readonly HasValue: boolean;
    readonly IsLoaded: boolean;
    readonly Value: T | null;
    readonly HasTypedId: boolean;
    readonly TypedId: K;
}
interface RefFactory {
    readonly None: DBRef<never, never>;
    To<K>(key: K): DBRef<never, K>;
    From<T, K = bigint>(value: T): DBRef<T, K>;
}
const DBRef: RefFactory;
type FileRef = DBRef<SoloDBFileHeader>;
type DirectoryRef = DBRef<SoloDBDirectoryHeader>;
const FileRef: RefFactory;
const DirectoryRef: RefFactory;
interface DBRefMany<T, K = bigint> extends Iterable<T> {
    readonly [index: number]: T;
    readonly Count: number;
    readonly IsLoaded: boolean;
    readonly HasPendingMutations: boolean;
    readonly WasCleared: boolean;
    Add(item: T): void;
    Item(index: number): T;
    Insert(index: number, item: T): void;
    IndexOf(item: T): number;
    Contains(item: T): boolean;
    Remove(item: T): boolean;
    RemoveAt(index: number): void;
    Clear(): void;
}
const DBRefMany: {new<T, K = bigint>(): DBRefMany<T,K>};
type FileRefMany = DBRefMany<FileRef>;
type DirectoryRefMany = DBRefMany<DirectoryRef>;
const FileRefMany: {new(): FileRefMany};
const DirectoryRefMany: {new(): DirectoryRefMany};
interface ISoloDBCollection<T> extends Query<T> {
    /** The collection name in the current database. */
    readonly Name: string;
    /** Whether this receiver is participating in a transaction. */
    readonly InTransaction: boolean;
    readonly IncludeType: boolean;
    /** Search the default full-text index. */
    Search(text: string | SearchQuery): Query<SearchHit<T>>;
    /** Search the named full-text index. */
    SearchIn(name: string, text: string | SearchQuery): Query<SearchHit<T>>;
    /** Reuse a query builder with parameters and the collection reader. */
    Compile<A extends unknown[], R>(build: (query: Query<T>, ...args: A) => R): (...args: A) => R;
    Unregister(handler: Function): void;
}
interface SearchIndexInfo {
    Name: string; Version: number; Storage: string; Tokenizer: string;
    Fields: { StoredPath: string; Alias: string; Weight: number }[]; PrefixLengths: number[];
}
interface SearchVerification {
    Name: string; IsValid: boolean; Findings: { Kind: string; ObjectName: string; Description: string }[];
}
interface OrderedQuery<T> extends Query<T> {
    ThenBy<K>(key: (item:T) => K): OrderedQuery<T>;
    ThenByDescending<K>(key: (item:T) => K): OrderedQuery<T>;
}
interface Query<T> {
    /** Sort the matching rows in memory by ascending key. */
    OrderBy<K>(key: (item:T) => K): OrderedQuery<T>;
    /** Sort the matching rows in memory by descending key. */
    OrderByDescending<K>(key: (item:T) => K): OrderedQuery<T>;
    /** Keep rows for which the predicate returns true. Evaluation starts when the query is consumed. */
    Where(filter: (item:T) => boolean): Query<T>;
    /** Project each matching row into a new value. */
    Select<U>(map: (item:T) => U): Query<U>;
    /** Discard the first n results. */
    Skip(n:number): Query<T>;
    /** Stop after at most n results. */
    Take(n:number): Query<T>;
    /** Count results, optionally applying a predicate. */
    Count(filter?: (item:T) => boolean): number;
    /** Stop at the first match and report whether one exists. */
    Any(filter?: (item:T) => boolean): boolean;
    /** Return the first match. Throws if no row matches. */
    First(filter?: (item:T) => boolean): T;
    /** Return the first match, or null if none matches. */
    FirstOrDefault(filter?: (item:T) => boolean): T | null;
    /** Read the remaining results into an array in query order. */
    ToArray(): T[];
}
interface ISoloDB {
    readonly ConnectionString: string;
    readonly FileSystem: IFileSystem;
    ListCollectionNames(): string[];
    WithTransactionAsync<T>(callback: (db: ISoloDB) => Promise<T>): Promise<T>;
    /** Commit when the callback returns. Throw to roll back. */
    WithTransaction<T>(callback: (db: ISoloDB) => T): T;
    GetCollection<T = Record<string, unknown>>(name: string): ISoloDBCollection<T>;
    GetUntypedCollection(name: string): ISoloDBCollection<Record<string, unknown>>;
}
const SoloDBEventsResult: { readonly EventHandled: 'EventHandled'; readonly RemoveHandler: 'RemoveHandler' };
type SoloDBEventsResult = 'EventHandled' | 'RemoveHandler';
interface SearchQuery { readonly Kind: string; readonly Text: string }
const SearchQuery: {
    AllWords(text: string): SearchQuery;
    Phrase(text: string): SearchQuery;
    Prefix(text: string): SearchQuery;
    TypeAhead(text: string): SearchQuery;
    LiteralChunks(text: string): SearchQuery;
    Fts5Syntax(text: string): SearchQuery;
}
interface SearchHit<T> {
    readonly Item: T;
    readonly Score: number;
}
interface SoloDBFileHeader {
    readonly Id: bigint;
    readonly Name: string;
    readonly FullPath: string;
    readonly DirectoryId: bigint;
    readonly Length: bigint;
    readonly Created: string;
    readonly Modified: string;
    readonly Metadata: Record<string, string>;
}
interface SoloDBDirectoryHeader {
    readonly Id: bigint;
    readonly Name: string;
    readonly FullPath: string;
    readonly ParentId: bigint | null;
    readonly Created: string;
    readonly Modified: string;
    readonly Metadata: Record<string, string>;
}
interface ISoloDBItemEventContext<T> extends ISoloDB {
    readonly CollectionName: string;
    readonly Item: EventItem<T>;
}
interface ISoloDBUpdatingEventContext<T> extends ISoloDB {
    readonly CollectionName: string;
    readonly Item: EventItem<T>;
    readonly OldItem: EventItem<T>;
}
