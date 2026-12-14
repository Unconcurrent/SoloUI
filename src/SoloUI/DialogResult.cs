namespace SoloUI;

/// <summary>How a dialog ended (sections 5 and 22).</summary>
public enum DialogResult
{
    /// <summary>No result yet; a window shown as a dialog keeps running.</summary>
    None,

    /// <summary>The user confirmed.</summary>
    OK,

    /// <summary>The user cancelled, or closed the dialog without choosing.</summary>
    Cancel,

    /// <summary>The user answered yes.</summary>
    Yes,

    /// <summary>The user answered no.</summary>
    No,
}
