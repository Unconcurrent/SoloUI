using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The SplitView page: a side pane of fixed width beside two panes split top and bottom.</summary>
internal static class SplitViewPage
{
    public static Control Create() => new SplitView
    {
        FixedPane = FixedPane.First,
        SplitterPosition = 180,
        First = Pane("The left pane keeps its width when the window resizes."),
        Second = new SplitView
        {
            Orientation = Orientation.Vertical,
            SplitterPosition = 160,
            First = Pane("Drag the line below to share the height."),
            Second = Pane("The bottom pane takes the rest."),
        },
    };

    private static Label Pane(string text) => new() { Text = text, Padding = new(16), Wrapping = Text.TextWrapping.Wrap };
}
