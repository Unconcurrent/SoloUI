using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal static class LabelPage
{
    internal static Control Create()
    {
        Label status = new() { Text = "Click the selectable action below." };
        Label action = new() { Text = "Click to activate, drag to select", TextSelectable = true, Padding = new(8) };
        Press activation = new(action);
        activation.Click += (_, _) => { status.Text = "Activated. Text can still be selected with a drag."; return default; };
        return new StackPanel
        {
            Dock = Edges.Fill,
            Padding = new(16),
            Spacing = 12,
            CrossAlignment = Alignment.Start,
            Controls =
            [
                new Label { Text = "Label", Font = new("Inter", 24) },
                new RuntimeCaption { Text = "Custom control using the same text selection." },
                new Panel
                {
                    Size = new(320, 28),
                    Controls = [new RuntimeDragHandle()],
                },
                new Label { Text = "Drag to select text, double-click a word, or triple-click a line. Select All includes trimmed text." },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Controls =
                    [
                        Aligned("Start", Alignment.Start), Aligned("Center", Alignment.Center), Aligned("End", Alignment.End),
                    ],
                },
                new Label
                {
                    Text = "Wrapped text keeps combining marks together: café, a\u0301, and complex-script text such as नमस्ते.",
                    Wrapping = TextWrapping.Wrap,
                    Size = new(320, 0),
                },
                new Label
                {
                    Text = "/home/music/An artist with a long name/An album with a long title/Track.flac",
                    Trimming = TextTrimming.CharacterEllipsis,
                    Size = new(320, 24),
                },
                new Label { Text = "Disabled text", Enabled = false },
                action,
                status,
            ],
        };
    }

    private static Label Aligned(string text, Alignment alignment) => new()
    {
        Text = text,
        Size = new(100, 40),
        HorizontalTextAlignment = alignment,
        VerticalTextAlignment = Alignment.Center,
    };
}
