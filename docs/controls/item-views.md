# Lists, trees, tables and rich views

`ListView`, `TreeView` and `TableView` show many items as painted rows. They read only the rows you can see, so scrolling through ten million items reads no more than scrolling through ten.

## Give the view a source

A source tells the view how many items there are and what each one says. For an in-memory collection, give the binding the records, their display text, and a unique stable key such as a database ID.

```csharp
var songs = ItemSource.FromItems(library, song => song.Title, song => song.Id);
var list = new ListView { Items = songs, SelectionMode = SelectionMode.Multiple };

// On refresh, keep the binding. Selected songs keep their selection by ID.
songs.ReplaceItems(refreshedLibrary);
```

The binding reads an indexed list directly. Keep each published list and its records stable and supply a new list on refresh. A sequence without random access is materialized once. The binding formats labels and validates keys on demand. A duplicate key or null label fails when observed. Before publishing a replacement it checks previously observed positions that still exist. Looking up a key that has never been read can scan the order. For indexed reverse lookup, implement `ItemSource` and return your own order snapshot. An item removed by a refresh loses its selection. For a fixed set of positions use `ItemSource.FromCount`.

### Custom indexed sources

Derive from `ItemSource` when you supply your own indexed data. The view asks for an item only when its row comes into view or is reported changed, and remembers it while it stays visible.

```csharp
sealed class Songs(List<Song> songs) : ItemSource
{
    public override int Count => songs.Count;
    public override string GetText(int index) => songs[index].Title;
}

var list = new ListView { Items = new Songs(library), SelectionMode = SelectionMode.Multiple };
```

After a binding changes, call `NotifyInserted`, `NotifyRemoved` or `NotifyChanged`. Call `NotifyReordered` for a new order with the same records, or `NotifyReset` for a replacement that may change membership.

### Keep the selection on the same items

Give each item a stable key, such as a database id, and the selection follows its items when the order changes:

```csharp
public override bool HasKeys => true;
public override long GetKey(int index) => songs[index].Id;
public override int IndexOfKey(long key) => songs.FindIndex(song => song.Id == key);
```

The view stores selection as ranges in a fixed indexed order. Ctrl+A selects the current membership with one range and leaves later inserts unselected. A reorder or reset maps retained selections to records with the same keys, including when the view was detached.

For large or remote bindings, override `GetOrderSnapshot()` to return a persistent `IItemOrderSnapshot` with fast positional and reverse lookup. Each returned snapshot must keep its membership and order after later notifications. The default keyed adapter copies a key array at initial binding and each published order change and builds a reverse index when needed. That cost belongs to source publication and remapping. Ctrl+A and painting consume the published order without copying the key array.

Without keys, the selection follows inserts and removals, but `NotifyReset` clears it, because the positions may now mean other items.

## Selecting and moving

- Click selects. With `SelectionMode.Multiple`, Ctrl+Click adds or removes a row and Shift+Click selects everything from the last chosen row.
- Up, Down, Home, End, PageUp and PageDown move the selection. Hold Shift to extend it, or Ctrl to move without selecting, then Space to select.
- Ctrl+A selects everything, and Ctrl+C copies the selected rows as text, one per line.
- Typing jumps to the next row whose text starts with what you typed, including accented letters and input-method text. The view searches a few thousand rows at a time without stopping the window; if your source can search faster, for example with a database query, override `FindPrefix`.
- Enter or a double click raises `ItemActivated`.

Read the selection with `IsSelected(index)`, `SelectedCount` and `SelectedRanges`, which lists runs of consecutive rows instead of every row.

## Trees

A `TreeView` shows `TreeNode` objects. A node with `HasChildren` shows an arrow even before its children exist; when it expands, `Expanding` lets you load them, even with `await`:

```csharp
var folder = new TreeNode("Documents") { HasChildren = true };
tree.Nodes.Add(folder);
tree.Expanding += async (_, e) =>
{
    foreach (var name in await LoadChildrenAsync(e.Node))
    {
        e.AddChild(new TreeNode(name));
    }
};
```

`AddChild` publishes the batch after every expansion handler succeeds. Callers awaiting an expansion share the node's load and receive its original failure if it fails. A collapse can leave the loaded children hidden. A node moved to another tree keeps its load, and expansion follows its new membership's latest request. Use `Node.Children` for independent model edits. To request a later reload, remove the children and set `ChildrenLoaded` to false.

Right expands a node or moves to its first child; Left collapses it or moves to its parent. Clicking the arrow expands or collapses without changing the selection.

## Tables

Use `TableSource.FromItems` for a list of ordinary records.

```csharp
List<User> users = [new(10, "Ana", true), new(2, "Mihai", false)];
var data = TableSource.FromItems(users, columns =>
[
    columns.Column("ID", user => user.Id, sortable: true),
    columns.Column("Name", user => user.Name),
    columns.Column("Active", user => user.Active, sortable: false),
]);
var table = new TableView { Items = data, Columns = data.Columns };
data.ReplaceItems([users[0], new User(3, "Elena", true)]);

record User(long Id, string Name, bool Active);
```

The source snapshots the collection, selector values and formatted cell text. If a selector or formatter throws while
preparing a replacement, the earlier rows stay visible. Sortable columns compare the actual values and keep input order
for ties. Pass a typed comparer for a custom order. Replacement keeps the
last sort and selections for surviving records. Equal records match in enumeration order by default. Add
`key: user => user.Id` to the factory if the same ID should survive changes to the record's other values.

The [external package example](../../apps/SoloUI.PackageConsumer/README.md#ordinary-records) opens this table.

### Shared records, independent queries and editing

A `TableRecordSource` owns the records and typed fields. Give each record a stable key and make one binding
with `CreateView()` per table. Each binding can sort independently. A successful save updates the shared record.

This complete example uses `decimal` for the age field because `NumericBox` implements `ICellEditor<decimal>`.
Select a row, then sort that table by a column. The other table keeps its order, and the selected key stays selected.
To try a refused save, edit an age, enter a value above 120, and press Enter. Correct the retained draft and press
Enter again to save.

```csharp
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var app = new Application();
        var people = new People();
        using var window = new Window
        {
            Title = "People",
            Size = new(720, 440),
            Controls =
            [
                new Grid
                {
                    Dock = Edges.Fill,
                    Columns = 2,
                    Controls = [CreateTable(people), CreateTable(people)],
                },
            ],
        };
        var result = app.Run(window);
        if (!result.IsSuccess) Console.Error.WriteLine(result.Error.Message);
        return result.IsSuccess ? 0 : 1;
    }

    private static TableView CreateTable(People people) => new()
    {
        Items = people.CreateView(),
        Columns =
        [
            new TableColumn("Name").Bind(people.Name),
            new TableColumn("Age").Bind(people.Age, static (_, _, _) =>
            {
                var editor = new NumericBox { Minimum = 0 };
                return new(editor, editor);
            }),
        ],
    };
}

internal sealed class People : TableRecordSource
{
    private readonly Dictionary<long, (string Name, decimal Age)> _records = new()
    {
        [10] = ("Ada", 32), [20] = ("Grace", 27), [30] = ("Lin", 40),
    };

    public People()
    {
        Name = new(this, key => _records[key].Name, value => value, null);
        Age = new(this, key => _records[key].Age, value => value.ToString(), SaveAgeAsync);
    }

    public TableField<string> Name { get; }
    public TableField<decimal> Age { get; }

    protected override IItemOrderSnapshot GetInitialOrder() => new Order([10, 20, 30]);
    protected override string GetRecordText(long key) => _records[key].Name;

    protected override ValueTask<Result<IItemOrderSnapshot, Exception>> QuerySortAsync(
        IItemOrderSnapshot current, TableField field, SortDirection direction, CancellationToken cancellationToken)
    {
        var keys = Enumerable.Range(0, current.Count).Select(current.GetKey);
        var sorted = ReferenceEquals(field, Age)
            ? keys.OrderBy(key => _records[key].Age)
            : keys.OrderBy(key => _records[key].Name);
        var order = direction == SortDirection.Descending ? sorted.Reverse() : sorted;
        return new(new Result<IItemOrderSnapshot, Exception>(new Order(order.ToArray())));
    }

    private ValueTask<Result<Exception>> SaveAgeAsync(long key, decimal age, CancellationToken cancellationToken)
    {
        if (age > 120)
        {
            return new(new Result<Exception>(new ArgumentOutOfRangeException(nameof(age), "Enter an age up to 120.")));
        }

        _records[key] = (_records[key].Name, age);
        return new(new Result<Exception>());
    }

    private sealed class Order(long[] keys) : IItemOrderSnapshot
    {
        public int Count => keys.Length;
        public long GetKey(int index) => keys[index];
        public int IndexOfKey(long key) => Array.IndexOf(keys, key);
    }
}
```

- Drag the line at a header's end to resize a column; double-click it to fit the column to its text.
- Click a header to sort, and again to reverse. The source proposes an order, and the binding publishes the winning
  result. The old order stays usable while the query runs. `QueryOrderAsync` can also replace the binding's membership
  after a filter or reload. A successful general query clears the prior sort indicator for every table sharing that
  binding because the query does not declare a field sort. A failed, canceled, or superseded result leaves the
  current indicator in place. Two bindings can have different orders while showing the same field values.
- Ctrl+C copies the selected rows with tabs between cells.

For a large filter, call `IItemOrderSnapshot.Prepare` on your fixed indexed result before returning it from the query.
Prepare on the same execution context that can safely read the index, such as the worker that built it. This validates
the key and position mapping without copying the index. Return the preparation result directly from the query so
invalid or canceled work leaves the old order in place. When the prepared result wins, the binding does not scan all
its rows again. Unprepared results keep the normal validation path, and a field sort still checks that membership
did not change.

With focus on the table, press F6 to focus a column header. Left, Right, Home and End move across headers and
bring them into view. Enter or Space sorts the focused sortable column. F6 or Escape returns to the cell area,
and Tab moves to the next control.

Start editing with F2 or by typing. An `ICellEditor<T>` validates its draft, and the field saves the typed value to the
original record key. If the save fails, the editor keeps the draft and displays the error. Enter retries the save.
Positional `TableSource` implementations can still read and save text through `GetCell` and `SetCellAsync`.

On the Component Showcase's **TableView** page, the **Historical dates** tab binds a `TableField<ContinuousDateOnly>` to a historical `DatePicker`. Focus a date cell and press F2. Enter `10/10/1582` to see the gap error, then correct it to `15/10/1582` to save. Escape keeps the record's previous value.

## Rich lists and grids

`VirtualListView` and `VirtualGridView` show real controls for visible records. Supply an ordered item source and a
synchronous generator. The same `ItemSource.FromItems` binding works here. Use `item.Source.GetText(item.Index)` for
prepared text or use `songs.GetItem(item.Index)` to read the typed record during generation. For later work, resolve
`item.Key` against the original `item.Source`, since its order may have changed. Use `ItemSource.FromCount` when an
immutable positional binding is enough.

```csharp
var list = new VirtualListView
{
    Items = ItemSource.FromCount(100_000, index => $"Track {index + 1}"),
    ItemHeight = 32,
    Generator = static (item, recycled) =>
    {
        var label = recycled as Label ?? new Label();
        label.Text = item.Source.GetText(item.Index);
        return label;
    },
};
```

The generator receives the source, record key and position at entry. Use the source and key for deferred work.
`CacheSize` limits retained idle controls outside the viewport. Focused controls and controls with pending operations
keep their original record association while offscreen, and those controls count separately from the idle cache.

### How scrolling reuses row pixels

Draw in local coordinates (`LocalBounds`). A fixed-height `VirtualListView` moves unchanged pixels by whole
physical pixels when the viewport has a uniform opaque backdrop and no covering layer. Ordinary `OnPaint`
overrides, subclasses and `VisualPart` implementations inherit this behavior without a declaration. Keep the same
item key and reuse the supplied control. Invalidate paint when its content changes.

Use `LocalBounds` for the arranged size at the local origin. `Size` is the requested size. Neither records a
position dependency. `Bounds` returns a `RectangleF` that includes position, so even `Bounds.Width` during
paint prevents reuse until a paint covers the whole visible area without reading position. A partial paint
keeps the previous dependency because it leaves pixels in place. Analyzer warning SUI1010 flags these reads in
paint overrides and callbacks. `Location`, `SurfaceToLocal`, `ScrollOffset` and `ScrollBar.Value` also
record position dependencies during paint.

SoloUI repairs a pinned, changed or position-dependent row at its affected location. A painter that reads
another control's `IsPointerOver` is also repaired. When focus changes, controls that read another control's
focus or the window's activation during paint repaint even if they are outside the selection.
For dependencies SoloUI cannot see, such as a window-relative offset stored by application code, override
`PaintTranslatesWithControl` or `PaintTranslatesWithOwner` on a visual part to return `false`. Use the damage
rectangle only for clipping. It must never determine the appearance of the content.

Select the view in the designer Inspector or read `InspectorState.ScrollCopyResult` for its last decision.
`Repair` identifies a painter or a zero-based row and its reason, for example
`Repair: row 2 (Ruler) read Bounds during paint`. `Repaint` means the viewport could not move safely, for example after an order change,
with estimated heights or when the old and new viewports do not overlap. In the browser, the moved rectangle
is submitted from the shared bitmap together with any separate damage. Only exposed and repaired areas need painting.

## Restore user column widths and splitter positions

Use stable keys on the window and the controls that should retain a user setting. A column key preserves its width if
the header is renamed or the column moves. Without column keys, the table restores widths only for an unchanged,
unambiguous ordered header schema.

```csharp
var table = new TableView
{
    PersonalizationKey = "orders",
    Columns = [new TableColumn("Order number") { PersonalizationKey = "number" }],
};
var split = new SplitView
{
    PersonalizationKey = "main-split",
    First = table,
    Second = new Label { Text = "Order details" },
    SplitterPosition = 220,
    Dock = Edges.Fill,
};
var window = new Window { PersonalizationKey = "order-window", Controls = [split] };
using var app = new Application();
app.Run(window, Path.Combine(userDataDirectory, "layout.json"));
```

A completed resize saves the new value once. An accepted splitter arrow step also saves once. Set
`PersistPersonalization = false` on either control to keep its authored settings. Alternatively supply a seekable,
readable, writable and truncatable stream to `Run`. The application leaves that stream open. A failed write can leave
incomplete stream contents. File storage replaces the previous snapshot atomically.
