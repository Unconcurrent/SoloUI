namespace SoloUI.Input;

/// <summary>The base of input event arguments that travel from a target control toward the window.</summary>
/// <remarks>
/// Set <see cref="Handled"/> to stop the event at the current control, after an <see langword="await"/> if needed; the
/// framework reads it when the handler completes. The arguments are reused by the window after the route completes.
/// </remarks>
public abstract class RoutedInputEventArgs : EventArgs
{
    private protected RoutedInputEventArgs()
    {
    }

    /// <summary>Gets or sets whether a handler dealt with the event, which stops it from going to further controls.</summary>
    public bool Handled { get; set; }

    /// <summary>Gets the presenter and input cause for this delivery.</summary>
    public InvocationContext Invocation { get; internal set; }

    /// <summary>Gets the modifier keys held.</summary>
    public KeyModifiers Modifiers { get; private protected set; }

    /// <summary>Gets when the input happened, as a timestamp of the application's clock.</summary>
    public long Timestamp { get; private protected set; }
}
