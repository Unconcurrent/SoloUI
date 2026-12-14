namespace SoloUI;

/// <summary>Describes an exception that application code threw into the framework, for <c>Application.UnhandledException</c>.</summary>
public sealed class ApplicationExceptionEventArgs : EventArgs
{
    internal ApplicationExceptionEventArgs(Exception exception) => Exception = exception;

    /// <summary>Gets the exception a handler, posted work or timer tick threw.</summary>
    public Exception Exception { get; }

    /// <summary>
    /// Gets or sets whether the application handled the exception. When no handler sets it, the exception ends
    /// <c>Application.Run</c>, which rethrows it. A handler may set it after an <see langword="await"/>.
    /// </summary>
    public bool Handled { get; set; }
}
