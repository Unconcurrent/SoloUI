namespace SoloUI;

public sealed partial class Application
{
    internal PersonalizationStore? Personalization { get; set; }
    private readonly HashSet<Window> _pendingPersonalization = [];

    /// <summary>Runs the application with the designated file for optional user personalization.</summary>
    /// <remarks>Completed changes replace the file atomically. Missing or invalid data leaves authored defaults.</remarks>
    public Result<Exception> Run(Window mainWindow, string personalizationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(personalizationPath);
        return RunCore(mainWindow, new PersonalizationStore(personalizationPath));
    }

    /// <summary>Runs the application with an optional caller-owned personalization stream.</summary>
    /// <remarks>
    /// The stream must support reading, writing, seeking and truncation. It remains open. A failed write
    /// can leave incomplete bytes in the stream. The live controls remain usable.
    /// </remarks>
    public Result<Exception> Run(Window mainWindow, Stream personalizationStream)
    {
        ArgumentNullException.ThrowIfNull(personalizationStream);
        return RunCore(mainWindow, new PersonalizationStore(personalizationStream));
    }

    internal void QueuePersonalizationRestore(Window owner)
    {
        if (Personalization is not null && !string.IsNullOrWhiteSpace(owner.PersonalizationKey) &&
            _pendingPersonalization.Add(owner))
        {
            Platform.Wake();
        }
    }

    private void RestorePersonalization()
    {
        if (Personalization is not { } store || _pendingPersonalization.Count == 0) { return; }
        var pending = _pendingPersonalization.Where(window => window.Host is { IsRetiring: false } host &&
            host.Application == this && _hosts.Contains(host)).ToArray();
        _pendingPersonalization.Clear();
        store.Admit(pending, _hosts);
        foreach (var window in pending)
        {
            if (window.Host is { IsRetiring: false } host && host.Application == this) { store.Restore(window); }
        }
    }

    internal void SavePersonalization(Control source, Func<PersonalizationValue?, PersonalizationValue?> change)
    {
        if (Personalization?.Commit(source, change) is { } failure)
        {
            Boundary.Observe(ReportRetiredActionFailureAsync(source, failure));
        }
    }
}

public partial class Window
{
    /// <summary>Gets the stable scope for personalized controls in this window.</summary>
    public string? PersonalizationKey { get; init; }
}
