namespace SoloUI.Platform.Wayland;

// Internal client-side protocol switches for the required host fallback checks.
[Flags]
internal enum WaylandBackendOptions
{
    None = 0,
    NoDecoration = 1,
    NoFractionalScale = 2,
    NoViewport = 4,
    NoCursorShapes = 8,
    LegacyShell = 16,
    NoPortalParentExport = 32,
    NoTextInput = 64,
    NoModalHints = 128,
    NoDataDevice = 256,
    NoPointerHold = 512,
    NoActivation = 1024,
}
