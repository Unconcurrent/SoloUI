using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The TabView page: fixed and closable tabs, adding tabs, and a tab that asks before it closes.</summary>
internal static class TabViewPage
{
    public static Control Create()
    {
        var added = 0;
        var status = new Label { Text = "Drag a tab sideways to move it; Escape while dragging puts it back." };
        var edited = new TabPage
        {
            Text = "Edited",
            Icon = Lucide.Get("pencil"),
            CanClose = true,
            Content = Note("This tab has unsaved changes, so closing it asks first."),
        };
        var tabs = new TabView
        {
            Dock = Edges.Fill,
            Pages =
            [
                new TabPage { Text = "General", Content = Note("A tab without a close button.") },
                new TabPage { Text = "Advanced", Content = Note("Ctrl+Tab and Ctrl+Shift+Tab switch tabs from anywhere here.") },
                edited,
                new TabPage
                {
                    Text = "Notes",
                    CanClose = true,
                    Content = Note("Use the tab's close button, middle-click it, or press Ctrl+W with focus on the tab strip."),
                },
            ],
        };
        tabs.TabClosing += async (_, e) =>
        {
            if (e.Page == edited && tabs.Window is { } window)
            {
                var options = new MessageDialogOptions { Buttons = MessageDialogButtons.YesNo };
                var answer = await MessageDialog.ShowAsync(window, "Close the edited tab and lose its changes?", options);
                e.Cancel = !answer.IsSuccess || answer.Value != DialogResult.Yes;
            }
        };
        tabs.TabClosed += (_, e) =>
        {
            status.Text = "Closed " + e.Page.Text + ".";
            e.Page.Dispose();
            return default;
        };
        var add = new Button { Text = "Add a tab", Style = ButtonStyle.Secondary };
        add.Click += (_, _) =>
        {
            added++;
            tabs.Pages.Add(new TabPage { Text = "New " + added, CanClose = true, Content = Note("Added tab " + added + ".") });
            tabs.SelectedIndex = tabs.Pages.Count - 1;
            return default;
        };

        return new Panel
        {
            Padding = new(16),
            Controls =
            [
                new StackPanel { Dock = Edges.Top, Orientation = Orientation.Horizontal, Spacing = 12, Controls = [add, status] },
                tabs,
            ],
        };
    }

    private static Label Note(string text) => new() { Text = text, Padding = new(16) };
}
