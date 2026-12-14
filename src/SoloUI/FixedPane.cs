namespace SoloUI;

/// <summary>Which pane of a split view keeps its size when the view is resized.</summary>
public enum FixedPane
{
    /// <summary>The first pane keeps its size; the second takes the change.</summary>
    First,

    /// <summary>The second pane keeps its size; the first takes the change.</summary>
    Second,

    /// <summary>Both panes keep their share of the space.</summary>
    None,
}
