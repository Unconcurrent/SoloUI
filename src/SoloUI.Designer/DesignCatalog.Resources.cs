namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private readonly Dictionary<object, string> _externalResources = new(ReferenceEqualityComparer.Instance);

    /// <summary>Names a resource that the application already owns and can supply at startup.</summary>
    /// <param name="instance">The exact borrowed asset.</param>
    /// <param name="expression">The ordinary typed application expression identifying that asset.</param>
    public void RegisterExternalResource(object instance, string expression)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        _externalResources.Add(instance, expression);
    }

    internal IEnumerable<KeyValuePair<object, string>> ExternalResources => _externalResources;

    internal bool TryExternalResource(object instance, out string? expression) =>
        _externalResources.TryGetValue(instance, out expression);
}
