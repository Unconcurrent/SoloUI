namespace SoloUI;

/// <summary>
/// A native window-system operation failed, for example because the display connection was lost or a window could not be created.
/// </summary>
/// <remarks>
/// SoloUI returns this exception inside a <see cref="Result{T, TError}"/> or <see cref="Result{TError}"/> and never throws it.
/// </remarks>
public sealed class PlatformException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public PlatformException()
    {
    }

    /// <summary>Creates the exception with <paramref name="message"/>.</summary>
    /// <param name="message">The description of the failure.</param>
    public PlatformException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with <paramref name="message"/> and the system failure that caused it.</summary>
    /// <param name="message">The description of the failure.</param>
    /// <param name="innerException">The failure that caused this one.</param>
    public PlatformException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
