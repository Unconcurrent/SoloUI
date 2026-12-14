namespace SoloUI;

/// <summary>Describes a framework resource required to start or continue the application.</summary>
public sealed class ResourceUnavailableException : Exception
{
    /// <summary>Creates a failure for an unavailable essential resource.</summary>
    public ResourceUnavailableException() : base("An essential application resource is unavailable.") { }

    /// <summary>Creates an essential resource failure with a description.</summary>
    public ResourceUnavailableException(string message) : base(message) { }

    /// <summary>Creates an essential resource failure retaining the original cause.</summary>
    public ResourceUnavailableException(string message, Exception innerException) : base(message, innerException) { }

    internal bool IsFrameworkFailure { get; private init; }

    internal static ResourceUnavailableException ForFrameworkResource(string message, Exception? cause)
    {
        if (cause is null) { return new(message) { IsFrameworkFailure = true }; }
        return new(message, cause) { IsFrameworkFailure = true };
    }
}
