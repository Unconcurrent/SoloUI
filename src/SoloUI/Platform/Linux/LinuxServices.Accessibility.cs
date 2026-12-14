namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxServices
{
    private LinuxAccessibility? _accessibility;

    internal LinuxAccessibility? Accessibility => _accessibility;

    internal void RegisterAccessibility(ILinuxAccessibilitySurface surface)
    {
        if (_desktop is not { } desktop || surface.AccessibilityHost is null || _disposed) { return; }
        _accessibility ??= new(desktop, _busPoll);
        _accessibility.Register(surface);
    }

    internal void NotifyAccessibilityGeometry(ILinuxAccessibilitySurface surface) => _accessibility?.GeometryChanged(surface);

    internal void UnregisterAccessibility(ILinuxAccessibilitySurface surface) => _accessibility?.Unregister(surface);
}
