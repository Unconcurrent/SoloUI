namespace SoloUI;

/// <summary>
/// The clipboard could not be read or written, for example because another program holds it or the window is not active.
/// </summary>
/// <remarks>
/// SoloUI returns this exception inside a <see cref="Result{T, TError}"/> or <see cref="Result{TError}"/> and never throws it.
/// </remarks>
public sealed class ClipboardUnavailableException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public ClipboardUnavailableException()
    {
    }

    /// <summary>Creates the exception with <paramref name="message"/>.</summary>
    /// <param name="message">The description of the failure.</param>
    public ClipboardUnavailableException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with <paramref name="message"/> and the system failure that caused it.</summary>
    /// <param name="message">The description of the failure.</param>
    /// <param name="innerException">The failure that caused this one.</param>
    public ClipboardUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
