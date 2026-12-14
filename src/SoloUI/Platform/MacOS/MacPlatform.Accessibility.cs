namespace SoloUI.Platform.MacOS;

internal sealed partial class MacPlatform
{
    internal bool IsPanelBlocking(MacSurface surface) => _services.IsPanelBlocking(surface);

    internal void RefreshAccessibility(MacSurface owner)
    {
        foreach (var surface in _surfaces)
        { if (surface.TopLevel == owner) { surface.RefreshAccessibility(); } }
    }

    internal void RetireAccessibilityOrigin(MacSurface surface, InputOrigin origin)
    {
        int index = (int)((ulong)origin.Token % (uint)_input.Length);
        if (_input[index].Origin == origin && _input[index].Surface == surface) { _input[index] = default; }
    }
}
