using System.Drawing;

namespace SoloUI;

/// <summary>The meaning of a control, independent of its CLR type or native platform.</summary>
public enum ControlRole
{
    /// <summary>Painting with no assistive meaning.</summary>
    Decorative,
    /// <summary>A group of related content.</summary>
    Group,
    /// <summary>Displayed text.</summary>
    Text,
    /// <summary>Artwork.</summary>
    Image,
    /// <summary>An action.</summary>
    Button,
    /// <summary>A checkable choice.</summary>
    CheckBox,
    /// <summary>One choice in a mutually exclusive group.</summary>
    RadioButton,
    /// <summary>An editable value.</summary>
    Edit,
    /// <summary>A value with a popup choice list.</summary>
    ComboBox,
    /// <summary>An indexed list.</summary>
    List,
    /// <summary>An indexed table.</summary>
    Table,
    /// <summary>An indexed hierarchy.</summary>
    Tree,
    /// <summary>A list record.</summary>
    ListItem,
    /// <summary>A table record.</summary>
    Row,
    /// <summary>A table field.</summary>
    Cell,
    /// <summary>A hierarchical record.</summary>
    TreeItem,
    /// <summary>A continuous adjustable value.</summary>
    Slider,
    /// <summary>A stepped adjustable value.</summary>
    SpinButton,
    /// <summary>Progress toward completion.</summary>
    Progress,
    /// <summary>A scrolling position.</summary>
    ScrollBar,
    /// <summary>A set of selectable pages.</summary>
    TabList,
    /// <summary>A selectable page.</summary>
    Tab,
    /// <summary>A collection of menu actions.</summary>
    Menu,
    /// <summary>A menu action or submenu.</summary>
    MenuItem,
    /// <summary>A top-level window.</summary>
    Window,
    /// <summary>A dialog.</summary>
    Dialog,
    /// <summary>A toolbar.</summary>
    ToolBar,
    /// <summary>A status region.</summary>
    Status,
    /// <summary>A semantic separator.</summary>
    Separator,
    /// <summary>A readable document.</summary>
    Document,
    /// <summary>A link.</summary>
    Link,
    /// <summary>Supplementary help.</summary>
    ToolTip,
    /// <summary>A calendar.</summary>
    Calendar,
}

/// <summary>Existing control state and additional meaning supplied by a control.</summary>
[Flags]
public enum ControlDescriptionState
{
    /// <summary>No state flags.</summary>
    None = 0,
    /// <summary>The control and its ancestors are visible.</summary>
    Visible = 1,
    /// <summary>The control and its ancestors are enabled.</summary>
    Enabled = 2,
    /// <summary>The control owns keyboard focus.</summary>
    Focused = 4,
    /// <summary>The control accepts focus requests.</summary>
    Focusable = 8,
    /// <summary>The control is busy.</summary>
    Busy = 16,
    /// <summary>The value is read-only.</summary>
    ReadOnly = 32,
    /// <summary>The choice is checked.</summary>
    Checked = 64,
    /// <summary>The choice has mixed state.</summary>
    Mixed = 128,
    /// <summary>The item is selected.</summary>
    Selected = 256,
    /// <summary>The item or popup is expanded.</summary>
    Expanded = 512,
    /// <summary>The value is protected and must not be disclosed.</summary>
    Password = 1024,
    /// <summary>The control does not intersect its current viewport.</summary>
    Offscreen = 2048,
    /// <summary>The view permits multiple selection.</summary>
    MultipleSelection = 4096,
}

/// <summary>Semantic operations; availability still follows current routing, state and lifetime.</summary>
[Flags]
public enum ControlAction
{
    /// <summary>No supported operation.</summary>
    None = 0,
    /// <summary>Request keyboard focus.</summary>
    Focus = 1,
    /// <summary>Invoke the existing activation.</summary>
    Invoke = 2,
    /// <summary>Cycle the existing checked state.</summary>
    Toggle = 4,
    /// <summary>Replace the editable value.</summary>
    SetValue = 8,
    /// <summary>Select the target exclusively.</summary>
    Select = 16,
    /// <summary>Add the target to the current selection.</summary>
    AddSelection = 32,
    /// <summary>Remove the target from the current selection.</summary>
    RemoveSelection = 64,
    /// <summary>Expand the target.</summary>
    Expand = 128,
    /// <summary>Collapse the target.</summary>
    Collapse = 256,
    /// <summary>Reveal the target using its owning viewport.</summary>
    ScrollIntoView = 512,
    /// <summary>Increase the adjustable value.</summary>
    Increment = 1024,
    /// <summary>Decrease the adjustable value.</summary>
    Decrement = 2048,
}

/// <summary>The numeric range of a control, in its own value units.</summary>
/// <param name="Value">The current value.</param>
/// <param name="Minimum">The lower bound.</param>
/// <param name="Maximum">The upper bound.</param>
/// <param name="SmallChange">One small increment.</param>
/// <param name="LargeChange">One large increment.</param>
public readonly record struct ControlValueRange(double Value, double Minimum, double Maximum,
    double SmallChange = 1, double LargeChange = 10);

/// <summary>A small semantic snapshot shared by inspection and platform accessibility.</summary>
/// <remarks>Authored selectors and CLR type names remain separate from this description.</remarks>
public struct ControlDescription
{
    /// <summary>Gets or sets the semantic role.</summary>
    public ControlRole Role { get; set; }
    /// <summary>Gets or sets the semantic role of an associated popup, including before it opens.</summary>
    public ControlRole? PopupRole { get; set; }
    /// <summary>Gets or sets the display name; this is not the authored selector name.</summary>
    public string Name
    {
        readonly get => NameDocument?.GetText() ?? field;
        set { field = value; NameDocument = null; }
    }

    internal Text.TextDocument? NameDocument { get; set; }
    /// <summary>Gets or sets the current value, or null when the control has no textual value.</summary>
    public string? Value
    {
        readonly get => DoubleValue is { } precise ? precise.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : SingleValue is { } number ? number.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : TextDocument?.GetText() ?? TextValue;
        set { DoubleValue = null; SingleValue = null; TextValue = value; TextDocument = null; }
    }

    // A moving range can be serialized without first allocating a formatted string.
    internal bool StreamText { get; init; }
    internal Text.TextDocument? TextDocument { get; set; }
    internal string? TextValue { get; private set; }
    internal float? SingleValue { get; private set; }

    internal double? DoubleValue { get; private set; }

    internal void SetDoubleValue(double number)
    {
        Value = null;
        DoubleValue = number;
    }

    internal void SetSingleValue(float number)
    {
        TextDocument = null;
        TextValue = null;
        DoubleValue = null;
        SingleValue = number;
    }

    /// <summary>Gets or sets the current state.</summary>
    public ControlDescriptionState State { get; set; }
    /// <summary>Gets or sets bounds in the containing surface's logical coordinates.</summary>
    public RectangleF Bounds { get; set; }
    /// <summary>Gets or sets the supported semantic operations.</summary>
    public ControlAction Actions { get; set; }
    /// <summary>Gets or sets an optional numeric range.</summary>
    public ControlValueRange? Range { get; set; }
    /// <summary>Gets or sets indexed virtual records, in addition to children in the existing control tree.</summary>
    public IControlRecords? Records { get; set; }
}

/// <summary>Indexed semantic records owned by an existing control and source, without a second control tree.</summary>
/// <remarks>Called on the UI thread. Each lookup describes only the requested record, including unrealized records.</remarks>
public interface IControlRecords
{
    /// <summary>Gets the current source identity; replacing it retires references to its records.</summary>
    object SourceIdentity { get; }
    /// <summary>Gets a version that changes when a positional key could name another record.</summary>
    int Version { get; }
    /// <summary>Gets the existing order revision, including keyed reordering that preserves record identities.</summary>
    int OrderVersion { get; }
    /// <summary>Gets a revision that changes when selected record membership changes, independently of keyed order.</summary>
    int SelectionVersion { get; }
    /// <summary>Gets the current record count.</summary>
    int Count { get; }
    /// <summary>Gets the number of currently selected records.</summary>
    int SelectedCount { get; }
    /// <summary>Gets the focused record key, or null when no record has focus.</summary>
    long? FocusedKey { get; }
    /// <summary>Finds a record at a surface logical point using the view's existing hit rules.</summary>
    /// <param name="point">The surface logical point.</param>
    /// <returns>The hit key, or null outside records.</returns>
    long? HitTest(PointF point);
    /// <summary>Reads at most the supplied span's length of selected keys, without scanning unselected records.</summary>
    /// <param name="keys">Receives the selected keys in current selection order.</param>
    /// <returns>The number written.</returns>
    int ReadSelectedKeys(Span<long> keys);
    /// <summary>Gets the stable key at a current order index.</summary>
    /// <param name="index">The current indexed position.</param>
    /// <returns>The key.</returns>
    long GetKey(int index);
    /// <summary>Finds a key through the source's existing index.</summary>
    /// <param name="key">The record key.</param>
    /// <returns>The current index, or -1 when absent.</returns>
    int IndexOfKey(long key);
    /// <summary>Describes the current record without realizing it.</summary>
    /// <param name="key">The record key.</param>
    /// <returns>The record description.</returns>
    ControlDescription Describe(long key);
    /// <summary>Performs an operation through the owning view's existing semantic authority.</summary>
    /// <param name="key">The record key.</param>
    /// <param name="action">One semantic operation.</param>
    /// <param name="value">The operation's optional value.</param>
    /// <returns>Whether the operation was admitted.</returns>
    ValueTask<bool> PerformActionAsync(long key, ControlAction action, string? value = null);
}

internal readonly record struct RecordSelectionRevision(int Attachment, int Binding, int Order, int Membership, int Mode);

internal interface IControlRecordSelection
{
    RecordSelectionRevision Revision { get; }
    bool ReplaceSelection(ReadOnlySpan<long> keys, RecordSelectionRevision expected, Func<bool> available);
}
