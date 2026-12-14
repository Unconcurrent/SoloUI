using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed class TerminalDockSplit : SplitView
{
    private TabPage? _header;

    internal TerminalDockSplit(TabPage header, bool first, Orientation orientation)
    {
        _header = header;
        DockFirst = first;
        Orientation = orientation;
        FixedPane = FixedPane.None;
        ShowFocusedPaneIndicator = true;
        UseOpaqueSplitter = true;
    }

    internal bool DockFirst { get; }
    internal string EdgeName => Orientation == Orientation.Horizontal ? DockFirst ? "left" : "right" : DockFirst ? "top" : "bottom";
    internal TabPage? Header => _header;
    internal Control? Docked => DockFirst ? First : Second;
    internal Control? Other => DockFirst ? Second : First;

    internal TabPage? ReleaseHeader()
    {
        var header = _header;
        _header = null;
        return header;
    }

    protected override void Dispose(bool disposing)
    {
        ReleaseHeader()?.Dispose();
        base.Dispose(disposing);
    }
}
