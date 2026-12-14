namespace SoloUI.Input;

/// <summary>Identifies the one pointer button whose press or release an event reports.</summary>
public enum PointerButton
{
    /// <summary>No button changed state, as in a move.</summary>
    None,

    /// <summary>The primary button, normally the left mouse button.</summary>
    Left,

    /// <summary>The middle button or pressed wheel.</summary>
    Middle,

    /// <summary>The secondary button, normally the right mouse button.</summary>
    Right,

    /// <summary>The first side button, which usually means Back.</summary>
    Back,

    /// <summary>The second side button, which usually means Forward.</summary>
    Forward,
}

/// <summary>The set of pointer buttons held during an input event. Values combine.</summary>
[Flags]
public enum PointerButtons
{
    /// <summary>No button is held.</summary>
    None = 0,

    /// <summary>The primary button is held.</summary>
    Left = 1,

    /// <summary>The middle button is held.</summary>
    Middle = 2,

    /// <summary>The secondary button is held.</summary>
    Right = 4,

    /// <summary>The first side button is held.</summary>
    Back = 8,

    /// <summary>The second side button is held.</summary>
    Forward = 16,
}
