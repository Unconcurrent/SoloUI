namespace SoloUI.Platform.X11;

// Internal client-side protocol switches for the native fallback checks.
[Flags]
internal enum X11BackendOptions
{
    None = 0,
    NoSharedMemory = 1,
    LegacyMonitorQuery = 2,
    NoInputMethod = 4,
}
