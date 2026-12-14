using System.Diagnostics.Tracing;

namespace SoloUI;

[EventSource(Name = "SoloUI-TerminalCycles")]
internal sealed class TerminalCyclesTrace : EventSource
{
    internal static readonly TerminalCyclesTrace Log = new();

    [Event(1)]
    public void Accepted(long window, long version, int width, int height, int route) =>
        WriteEvent(1, window, version, width, height, route);

    [Event(2)]
    public void Work(long window, long version, long outputBytes, int viewport, int rows, int columns, int head, int tail) =>
        WriteEvent(2, window, version, outputBytes, viewport, rows, columns, head, tail);
}
