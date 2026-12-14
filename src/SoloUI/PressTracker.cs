namespace SoloUI;

/// <summary>
/// The press tracking every activation shares: a press, the pointer leaving and returning while pressed, and a release that
/// activates only inside. Press is built on it, and painted multi-part components such as tab strips use it per part.
/// </summary>
internal sealed class PressTracker
{
    /// <summary>Gets whether a pointer or key press is in progress.</summary>
    public bool IsPressed => IsPointerPressed || IsKeyPressed;

    /// <summary>Gets whether a pointer press is in progress.</summary>
    public bool IsPointerPressed { get; private set; }

    /// <summary>Gets whether a Space key press is in progress.</summary>
    public bool IsKeyPressed { get; private set; }

    /// <summary>Starts a pointer press.</summary>
    public void PressPointer() => IsPointerPressed = true;

    /// <summary>Starts a key press.</summary>
    public void PressKey() => IsKeyPressed = true;

    /// <summary>Ends a pointer press; returns whether it activates, which it does only when released inside.</summary>
    public bool ReleasePointer(bool inside)
    {
        var activates = IsPointerPressed && inside;
        IsPointerPressed = false;
        return activates;
    }

    /// <summary>Ends a key press; returns whether it activates.</summary>
    public bool ReleaseKey()
    {
        var activates = IsKeyPressed;
        IsKeyPressed = false;
        return activates;
    }

    /// <summary>Ends every press without activating.</summary>
    public void Cancel()
    {
        IsPointerPressed = false;
        IsKeyPressed = false;
    }
}
