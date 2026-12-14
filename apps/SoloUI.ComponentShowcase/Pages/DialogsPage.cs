using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The Dialogs page: message boxes, a custom dialog, and the system's open and save dialogs.</summary>
internal static class DialogsPage
{
    public static Control Create()
    {
        var result = new Label { Text = "Each button shows its dialog's result here." };
        var page = new StackPanel { Padding = new(16), Spacing = 12, CrossAlignment = Alignment.Start };

        Button Action(string text, Func<Window, ValueTask<string>> run)
        {
            var button = new Button { Text = text, Style = ButtonStyle.Secondary };
            button.Click += async (_, _) =>
            {
                if (page.Window is { } window)
                {
                    result.Text = await run(window).ConfigureAwait(true);
                }
            };
            return button;
        }

        page.Controls.Add(Action("Show a message", static window => Ask(window, "The file was saved.", new MessageDialogOptions())));
        page.Controls.Add(Action("Ask Yes, No or Cancel", static window => Ask(
            window,
            "Save the changes to the document before closing?",
            new MessageDialogOptions
            {
                Title = "Unsaved changes",
                Buttons = MessageDialogButtons.YesNoCancel,
                Icon = MessageDialogIcon.Warning,
            })));
        page.Controls.Add(Action("Open a custom dialog", static async window =>
            Describe(await Custom().ShowDialogAsync(window).ConfigureAwait(true))));
        page.Controls.Add(Action("Open a file", static async window =>
            await OpenFileDialog.ShowAsync(window).ConfigureAwait(true) is { IsSuccess: true } path
                ? "Chose " + path.Value
                : "No file chosen."));
        page.Controls.Add(Action("Save a file", static async window =>
            await SaveFileDialog.ShowAsync(window, new SaveFileOptions { SuggestedName = "notes.txt" }).ConfigureAwait(true)
                is { IsSuccess: true } path
                ? "Save to " + path.Value
                : "Not saved."));
        page.Controls.Add(result);
        return page;
    }

    private static async ValueTask<string> Ask(Window window, string message, MessageDialogOptions options) =>
        Describe(await MessageDialog.ShowAsync(window, message, options).ConfigureAwait(true));

    private static string Describe(Result<DialogResult, PlatformException> answer) =>
        answer.IsSuccess ? "The dialog ended with " + answer.Value + "." : "The system refused the dialog: " + answer.Error.Message;

    // A dialog of the application's own: a message, then OK as the default button and Cancel for Escape.
    private static Dialog Custom()
    {
        var ok = new Button { Text = "OK" };
        var cancel = new Button { Text = "Cancel", Style = ButtonStyle.Secondary };
        var dialog = new Dialog { Title = "Custom dialog", DefaultButton = ok, CancelButton = cancel };
        ok.Click += (_, _) =>
        {
            dialog.DialogResult = DialogResult.OK;
            return default;
        };
        dialog.Controls.Add(new StackPanel
        {
            Dock = Edges.Fill,
            Spacing = 12,
            Controls =
            [
                new Label { Text = "Enter accepts with OK; Escape cancels." },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Controls = [ok, cancel] },
            ],
        });
        return dialog;
    }
}
