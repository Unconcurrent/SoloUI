namespace SoloUI.Input;

/// <summary>What a drop does with the dragged data. Values combine when a source allows several.</summary>
[Flags]
public enum DragEffects
{
    /// <summary>The drop is refused.</summary>
    None = 0,

    /// <summary>The target copies the data.</summary>
    Copy = 1,

    /// <summary>The target takes the data, and the source removes it.</summary>
    Move = 2,

    /// <summary>The target records a link to the data.</summary>
    Link = 4,
}
