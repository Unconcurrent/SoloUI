using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The GroupBox page: titled groups, one with a selectable title.</summary>
internal static class GroupBoxPage
{
    public static Control Create() => new StackPanel
    {
        Padding = new(16),
        Spacing = 16,
        CrossAlignment = Alignment.Start,
        Controls =
        [
            new GroupBox
            {
                Text = "Account",
                Content = new StackPanel
                {
                    Spacing = 8,
                    Controls = [new Label { Text = "Signed in as a guest." }, new Button { Text = "Sign in" }],
                },
            },
            new GroupBox
            {
                Text = "A title you can select and copy",
                TextSelectable = true,
                Content = new Label { Text = "Drag over the title above, then press Ctrl+C." },
            },
        ],
    };
}
