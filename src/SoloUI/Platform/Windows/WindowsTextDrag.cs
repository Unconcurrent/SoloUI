using SoloUI.Text;

namespace SoloUI.Platform.Windows;

internal sealed class WindowsTextDrag(WindowsSurface surface, nint data, TextMoveSource source)
{
    private static readonly Guid _unknown = new("00000000-0000-0000-C000-000000000046");

    private readonly nint _window = surface.Handle;
    private readonly nint _identity = Identity(data);

    internal TextMoveSource Source { get; } = source;

    internal bool IsCurrent => ReferenceEquals(surface.ActiveTextDrag, this) &&
        surface.Handle != 0 && surface.Handle == _window && surface.Visible;

    internal bool Matches(nint data) => IsCurrent && _identity != 0 && _identity == Identity(data);

    // The drag operation holds the data object alive until this association is cleared.
    private static nint Identity(nint data)
    {
        if (data == 0 || WindowsCom.Query(data, _unknown, out var identity) < 0) { return 0; }
        WindowsCom.Release(identity);
        return identity;
    }
}
