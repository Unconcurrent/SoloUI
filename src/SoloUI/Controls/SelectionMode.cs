namespace SoloUI.Controls;

/// <summary>How many items of an item view the user can select.</summary>
public enum SelectionMode
{
    /// <summary>None; the focused item still moves.</summary>
    None,

    /// <summary>At most one.</summary>
    One,

    /// <summary>Any number, with Ctrl and Shift.</summary>
    Multiple,
}

/// <summary>Arguments naming one item of an item view.</summary>
/// <param name="index">The item's position.</param>
public sealed class ItemEventArgs(int index) : EventArgs
{
    /// <summary>Gets the item's position.</summary>
    public int Index { get; } = index;
}
