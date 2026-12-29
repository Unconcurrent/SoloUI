# SoloDB Browser

Press F1 or choose **Help → SoloDB Browser README** to read this guide offline, even before opening a file. Use the topic list to jump to a section. Help also links to the SoloDB library README, individual guides, the changelog and the SQLite language reference.

On Windows and Linux, press F10 or Alt and use the arrow keys to explore File, View, Query and Help. Press Escape to return to your work. On macOS use the system menu bar. Use Ctrl+O to open a database, Ctrl+W to close it and Ctrl+S to save the active query or script to a file. On macOS use Command in place of Ctrl for these shortcuts.

SoloDB Browser uses [.NET SoloDB 1.4.3](https://www.nuget.org/packages/SoloDB/1.4.3). Compatible files created with 1.4.2 are supported. Before opening a file with legacy `Decimal` or `BigInteger` values, run `MigrateDecimal<T>` for each affected collection in the .NET application that owns the model.

Open an existing file with **Open database…** or pass its path as the first command-line argument. Browser recognizes SoloDB by its catalog and file system tables. SoloDB files use the normal writable connection and migration behavior. Ordinary SQLite files open directly without adding a SoloDB catalog. Use a working copy to try changes.

Use **Close database** beside **Open database…** to release the active file and keep the Browser open. If a document, import, query, parameter or handler is at risk, press Escape to keep working. Discard applies only to the listed work for that file. Other database workspaces stay available.

## SQLite tables and views

Choose a table or view on the left. **Rows** reads 100 rows at a time. Click a heading to sort and select a row to see the storage class and full value of each cell. **Schema** shows the definition, indexes and triggers. **SQL** starts with ten rows from the first object. For an empty file, run a CREATE TABLE statement here. Press Ctrl+Space to complete names and Ctrl+Enter to run the batch. Selecting another table leaves your query and output open.

Use **Edit row** or **New row** to change several columns together. Choose TEXT, INTEGER, REAL, BLOB (hexadecimal bytes) or NULL. Untouched columns on insert use the database default. Save checks the original row and storage classes in one transaction. SQLite constraints, triggers and foreign key actions apply. Refresh if another writer has changed the row. Cancel leaves the database unchanged.

Ordinary tables use the physical rowid. WITHOUT ROWID tables use the whole primary key. Views, virtual tables, generated columns and tables hiding every rowid alias are read-only in the grid. The SQL workspace runs the SQL you enter, including writes.

## Documents and files

Select a collection on the left and open **Documents** to browse it. While SQL or TypeScript is active, selecting a collection updates Documents and the index list. The editor, its parameters and the previous results stay in place. The grid reads 100 documents per page. The database icon marks the primary key and fields for which SQLite can use an index to order the collection. Click a column heading to sort, then click again to reverse it. Columns adjust to the data and available space. Drag a heading divider to keep a chosen width across refreshes, or double-click the divider to fit the visible cells.

The filter accepts a SQLite condition such as `Id > 100` or `Value ->> '$.Stock' < 5`. It works on the stored representation. Where a search index exists, choose its name in the filter menu and enter search terms. SoloDB ranks those results by relevance. Clear the filter and apply it to return to column sorting.

The first column identifies the physical row. A custom document key or an ordinary field named `Id` appears separately. Select a field to see its type. Edit text directly, choose a Boolean, toggle flags, enter a decimal with a decimal point or use ISO date and time text. Use **Open** or Enter to inspect nested values. The path above the fields follows your selection. **Parent** moves up one level.

For a date, time or duration, type in the field or use the icon or Alt+Down. **Apply** stages the value. Escape cancels the picker. Choose a calendar day, adjust hours, minutes and seconds, select a date-time kind or enter a signed UTC offset. A duration can include a sign and days, such as `-2.01:02:03.004`. DateTime retains seven fractional digits and its kind. SoloDB 1.4.3 stores DateTimeOffset as UTC milliseconds. The preview shows the instant in UTC, and reopening displays UTC. TimeOnly and TimeSpan also use whole milliseconds. Correct any finer fraction before committing. These controls also work inside objects and arrays.

In an array, add an item after the selection, move it up or down, or remove it. Tuple positions are fixed. For a dictionary, enter a key of the indicated type before adding or renaming an entry. Keys must be distinct after conversion. For example, `7` and `07` denote the same Int32 key. Use the case or type selector for a union or polymorphic value. Binary fields have a byte preview and import and export actions. **Remove** omits a field. **Null** stores an explicit null where allowed. **Set value** creates a default, including an empty string. The grid and inspector show `(absent)` for a missing field. Untyped strings appear in JSON quotes, so `"null"`, `null` and `""` remain distinct. **Copy cell** copies the string itself. For untyped data enter JSON with quotes around strings. **JSON** also exposes the editable representation of a structured field. Decimal and formatted time values use strings there.

**New** starts a document. **Commit document** writes it to the open database immediately. **Review changes** opens **Drafts** to compare your edits with their starting values before committing. If the stored row changed, inspect the proposed update against the current row. **Reconcile** keeps your edits on top of that row, including your versions of conflicting fields and changed arrays. You can still edit or discard the proposal before committing.

**Delete document** opens a review of the selected document and its relationships. Check which dependent documents will be deleted, which shared targets will remain and which drafts will be discarded. A restricted link must be removed before deleting. If the affected documents change during review, refresh and review again.

Use **Choose** on a reference to find a document, file or directory by name, key or path. Inspect a target, link it, replace it or unlink it. **Linked** lists current targets. **Follow** opens the destination or lets you choose among several. **Back** returns to the source document, field and filter with pending work intact.

**Files** uses paths inside the open database. Page through a PDF, zoom an image, or move through text and hexadecimal previews. **Export** saves a local copy. Folder creation, moves, renames and deletion affect stored files immediately. **Import** stages a local file. When a folder is selected, it is the destination for **Import** and **New folder**. A staged import’s destination follows the selected directory when you move or rename that directory or an ancestor. Review imports with pending document edits in **Drafts**. **Edit draft** returns to the first invalid field or the latest edited value, including nested items. **Open destination folder** visits an import’s target. **Commit all** applies the listed changes in a single transaction.

With no file selected, entry actions are unavailable; **Back** is available only after navigating. Guidance and preview state follow the selection and file origin. A close prompt lists pending documents, imports, unsaved SQL or TypeScript workspaces, SQL parameters and active app-lived handlers. **Keep work** is the safe default and returns to the relevant workspace. In **Drafts**, **Count** means changed top-level document fields; nested edits under one field count once, while imports show bytes.

To create a regular or unique index, select the field and choose **Add index** or **Unique index**. Select an index on the left to see its fields and kind. Press Enter or choose **Definition…** to select text or copy the complete definition. **Drop…** asks for confirmation before removing the index. Search indexes also support **Verify**, **Rebuild** and **Optimize**.

## SQL and TypeScript

Run the editor with **Run**, Ctrl+Enter or Command+Enter. Open and save SQL and TypeScript files from their respective editors. Switching databases keeps separate editor text. Save work to disk to retain it after exit.

**SQL** runs raw SQLite on a SoloDB connection. The first query reads up to ten documents from the first collection in name order, using `json(Value)` to decode each stored document. **Autocomplete** offers table, column and function names, including ordinary SQL tables and views. Bind named parameters with a JSON object, for example `{"threshold":12}` for `@threshold`. **Find parameters** adds missing names to the object. Ctrl+Space suggests tables, columns and functions. F8 moves to the next diagnostic. The editor prepares statements without running them. It tracks table and view names introduced earlier in the batch. SQLite checks their contents and columns at execution. Scroll through all returned rows or use **Export CSV** for the selected result set. Large results use temporary storage until you clear or replace them. The detail view distinguishes text, integers, real values, blobs and SQL NULL. Finish an explicit transaction within the same Run. SoloDB Browser rolls back any transaction still open at the end of the batch. Select a row to read its full values. Raw SQL sees encoded values, including numeric keys, and bypasses document editing and relation bookkeeping.

**TypeScript** checks the script with the TypeScript compiler before executing it in QuickJS. See **Type declarations** for the current database. The open database is `db`. Collections with usable identifiers are available directly. For another name, use `db.GetCollection("Product catalog")`. A collection created during a script is available by its direct name on the next run. The last expression appears in **Console**. For example, if Meeting is first, the editor starts with `Meeting.Take(10).ToArray()`. With no collections, both editors start with a query for collection names.

Type `Products.` to see collection members or press Ctrl+Space to complete a prefix. Choose with the arrow keys and Enter or Tab, or click a suggestion. Escape dismisses the list. Inspect the selected signature and documentation beside the list. A diamond marks an indexed field. Hover over a name or a marked error for an explanation. The line below the editor highlights the active argument. Select a row in **Problems** or press F8 or Shift+F8 to move between issues. Analysis uses the same database declarations as Run and leaves the draft unexecuted.

Use Ctrl+F to find, F3 to repeat, Ctrl+H to replace and Ctrl+/ to toggle comments. Indent or unindent selected lines with Tab or Shift+Tab. Alt+Up or Alt+Down moves lines. Add Shift to duplicate them. Ctrl+Shift+K deletes the current line.

**Console** separates runs and expands arrays and objects on demand. Expand a row to compare a date with its underlying number. In a mixed array, each row carries its own collection type. Objects constructed in the script show their JavaScript values. **Raw text** keeps the console text for copying. Use the page controls in either view to inspect earlier output, then **Latest** to follow new messages. Large arrays expand in ranges. **Copy value** copies a scalar without its label. **Save output** exports all pages. **Clear output** clears both views while keeping trigger handlers installed. Drag the horizontal divider to change the output height. **Hide output** gives that space back to the editor until the next run.

For a database with a Products collection, run this once.

```ts
Products.OnUpdated(ctx => {
    console.log(ctx.CollectionName, ctx.OldItem, ctx.Item)
})
```

Edit a product in Documents. The console records the callback and the outcome of the editor transaction separately. **Triggers** shows each active handler and its function body. Remove it there, call `Unregister` with the same function, or return `SoloDBEventsResult.RemoveHandler` from a handler. Running registration code twice installs two handlers. Handlers stay with their original open database across script runs and database switches until removed, the file closes or the application exits. They run for changes made through that instance.

The callback's `ctx` is the borrowed SoloDB event context. The globals `db` and `Products` keep their original receivers. SoloDB decides which operations can run on each receiver. An event can fire before a transaction rolls back. A transaction callback receives its own database object.

```ts
db.WithTransaction(tx => {
    const products = tx.GetCollection("Products")
    console.log(products.Take(5).ToArray())
})
```

Use `WithTransactionAsync` for asynchronous callbacks. The context is valid for the duration of its callback. **Stop** interrupts running JavaScript or the active SQLite statement. If you stop SQL inside an unfinished transaction, SoloDB Browser rolls it back before returning the connection. Earlier committed writes remain.

## Recorded types and the .NET boundary

SoloDB Browser combines compatible fields from the writer history in `SoloDBCollections.TypeInformation`. A projection that omits a field retains its earlier codec. Conflicting descriptions fall back to JSON. Recorded models describe earlier writers. Older or polymorphic records can differ. Missing descriptions appear as JSON or TypeScript `unknown`. Use `GetUntypedCollection` for the stored values. A TypeScript type annotation alone does not install a CLR model or change a database's serialization rules.

The bridge uses `bigint` for physical identifiers, 64-bit integers and arbitrary-precision integers. Decimals use exact decimal strings. Script dates and times use the numbers from the recorded codec. The desktop editor converts them to readable text. Collection operations use PascalCase, including `Products.Insert`, `Products.Update` and `Products.GetById(1n)`.

For writable physical IDs, typed reads expose the row ID as `Id`. A stored field with that name keeps its own value. A retrieved object and its JavaScript spread copy keep their physical row identity, read defaults and references. As with other shallow copies, they share the same relationship lists. JSON serialization drops that identity. For a detached document with no recorded physical or custom key, use `ReplaceOne` with an explicit predicate. Insert inputs allow omitted fields, except a required custom key. A missing non-nullable scalar reads as its CLR default without materializing that field on an unrelated update. Reference values can be null. An event payload can omit the physical ID. For untyped JSON, a direct update of the object keeps untouched number tokens intact. Structural operations such as `shift`, `splice`, `reverse` and `sort` move the stored tokens with their array elements. Arithmetic, copying individual numbers into new objects and other JavaScript calculations use binary floating point.

Use `GetById`, `TryGetById` and `Delete` with `{ RowId: 1n }` for a physical row or `{ TypedId: key }` for a custom key. For example, `Prices.GetById({ TypedId: shipment.Price.TypedId })` resolves the same key as the typed reference. When both identifiers are `bigint`, specify which one you mean. A bare `1n` is ambiguous and will fail. For other key types a bare bigint selects a physical row and the custom key can be passed directly, such as `Fares.GetById("17.59")` for a decimal key. The reference picker accepts that same displayed key.

For a recorded reference, check `HasValue` and inspect `Value`. Use `DBRef.From(target)` with a persisted document or `DBRef.To(key)` for a known key. On a typed reference, the key names the destination’s recorded custom identity, even for Int64. On an ordinary reference it is a physical row Id. A new `DBRef.To(key)` has a pending key and reports `Id` as `0n` until the receiving field resolves it. After a successful write, read the resolved reference from the document you passed to the collection. Its `Id` is the physical row. A separately held factory value stays pending. For many-valued relationships, iterate the collection or use `Count`, `Add`, `Remove` and `Clear`, then update the owner. Use file and directory references for filesystem links. The reference uses the same database or transaction receiver as its source row.

Initial Skip and Take run in SoloDB. JavaScript predicates, projections, ordering and mutation functions execute in QuickJS. Sorting in a script materializes the requested sequence. Decimal strings compare lexicographically in JavaScript. Use the document grid for stored numeric ordering. `Compile` builds the JavaScript query on each call and reuses SoloDB's compiled paged reader for ordinary typed rows. Untyped or custom-key queries use a physical row reader ordered by ID. JavaScript callbacks remain JavaScript and are never compiled to CLR expressions. Existing full-text indexes support Search, SearchIn, ListSearchIndexes, VerifySearchIndex, OptimizeSearchIndex, RebuildSearchIndex and DropSearchIndexIfExists.

A metadata-only session has three CLR-specific boundaries.

* Creating a search index with `EnsureSearchIndex` requires CLR string-member expressions that the model serializer can resolve. Create the search definition in the application that owns the model.
* `MigrateDecimal<T>` requires the actual runtime type and its numeric field codecs.
* F# `CompileQuotation` overloads require executable F# quotations. Stored descriptions do not contain them.

## Linux x64 and macOS on Apple silicon

Close Browser and run the installer again to upgrade. On Linux it installs under `~/.local/opt/solodb-browser` with a single application menu entry. On macOS it installs in `~/Applications`. The macOS build is unsigned.

```sh
curl -fsSL https://solodb.org/solodb-browser/install.sh | sh
```

## Windows installation and updates

Run `SoloDB-Browser-Setup-x64.exe` and choose **Install for me only** or **Install for all users**. The first option installs under your local application data. The second requires administrator approval, defaults to Program Files and creates shared shortcuts. Both modes add a Start menu shortcut and offer a desktop shortcut. For unattended installation, specify `/CURRENTUSER` or `/ALLUSERS`. Use Windows Installed apps to uninstall. Keep databases and scripts in your own documents folder.

To upgrade an earlier installation, close the application and run Setup again in the same scope. Versions through 1.0.22 use an earlier update location and need this manual upgrade.

The installed application checks for updates at startup and every 15 minutes. The version button in the status bar also checks on demand. Updates download in the background. When the status reads **Install on exit**, save your work and close all SoloDB Browser windows normally. Setup waits for the application to exit. Open SoloDB Browser from the same shortcut after installation. Portable archives do not update themselves.

An all-users installation runs and downloads updates without administrator rights. The download stays in the current user's local application data. Close SoloDB Browser in all Windows sessions before updating. Windows requests administrator approval when Setup starts. If another user is still running the application, your download stays available for your next normal exit. If approval is declined or Setup fails, use **Retry** to request installation on exit again. A per-user installation updates without elevation.

## Build locally

Run `dotnet run --project apps/SoloDB.Browser -- path/to/database.db` from the repository root. The project targets .NET 10. Run `python apps/SoloDB.Browser/package.py` for self-contained Windows x64, Linux x64 and macOS arm64 archives in `artifacts/SoloDB.Browser`. Use `--target win-x64`, `--target linux-x64` or `--target osx-arm64` to build just one. The macOS archive contains an unsigned application bundle.

For Windows Setup, use Python 3.11 or later and Inno Setup 7. From the repository root run

```powershell
python apps/SoloDB.Browser/package.py --target win-x64 --version 1.0.0 --iscc "C:\Program Files\Inno Setup 7\ISCC.exe"
```

This creates unsigned Setup and a local release tree in `artifacts/SoloDB.Browser/solodb-browser`. Nothing is uploaded. The Windows updater uses `https://solodb.org/solodb-browser/updates/windows-x64.json` and `releases/windows-x64/<version>/SoloDB-Browser-Setup-x64.exe` under the same product directory. Give each release a new three-part version. The manifest describes the exact installer bytes by size and SHA-256. If the installer is signed later, regenerate the manifest from that final file.
