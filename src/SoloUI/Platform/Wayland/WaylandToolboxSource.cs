using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed record WaylandToolboxSource(ToolboxDrag Receipt, DragData Data, WaylandInputSurface Origin, InputOrigin Press,
    Action<WaylandDataSource, int> Receive)
{
    internal const string Mime = "application/x-soloui-toolbox";
    internal static ReadOnlySpan<byte> EncodedMime => "application/x-soloui-toolbox\0"u8;
}
