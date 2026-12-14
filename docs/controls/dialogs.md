# Dialogs

A dialog is a window that sits above another window, its owner, and asks the user something. While a dialog is open, the owner and its popups ignore clicks and keys, so the user answers the dialog first. Everything else keeps working: other windows, timers and the owner's painting and resizing.

## Show any window as a dialog

Call `ShowDialogAsync` with the owner. It finishes when the dialog closes and tells you how it ended.

```csharp
var settings = new Window { Title = "Settings", Controls = [/* ... */] };
var shown = await settings.ShowDialogAsync(mainWindow);
if (shown.IsSuccess && shown.Value == DialogResult.OK)
{
    SaveSettings();
}
```

To close the dialog with an answer, set `DialogResult`, for example from a button's `Click` handler. The window closes through its normal `Closing` event, so a `Closing` handler can still keep it open; the answer is then cleared.

If the dialog closes without an answer, because the user pressed Escape, used the window's close button, or the owner closed, the result is `DialogResult.Cancel`. If the system cannot create the window, the result holds the `PlatformException` instead.

A dialog can open its own dialog. The owner must already be shown, and a window can only be shown once; otherwise `ShowDialogAsync` throws `InvalidOperationException`.

## Dialog: default and cancel buttons

`Dialog` is a window with two shortcuts:

- Enter presses `DefaultButton`. Its `Click` handler sets `DialogResult` to close the dialog.
- Escape presses `CancelButton`. When its `Click` handlers finish without setting a result, the dialog closes with `Cancel`. Without a cancel button, Escape simply closes the dialog with `Cancel`.

A control that handles Enter or Escape itself, such as a focused button, keeps it.

```csharp
var dialog = new Dialog { Title = "Rename" };
var ok = new Button { Text = Strings.OK };
ok.Click += (_, _) => { dialog.DialogResult = DialogResult.OK; return default; };
var cancel = new Button { Text = Strings.Cancel, Style = ButtonStyle.Secondary };
dialog.Controls.Add(/* the name box and both buttons */);
dialog.DefaultButton = ok;
dialog.CancelButton = cancel;
```

## MessageDialog: a ready-made question

`MessageDialog.ShowAsync` shows a message with standard buttons and returns the button the user pressed.

```csharp
var answer = await MessageDialog.ShowAsync(mainWindow, "Delete the selected rows?", new MessageDialogOptions
{
    Title = "Delete",
    Buttons = MessageDialogButtons.YesNo,
    Icon = MessageDialogIcon.Warning,
});
```

The buttons are `OK`, `OKCancel`, `YesNo` and `YesNoCancel`. Enter presses OK or Yes. Escape presses Cancel, or No when there is no Cancel, or OK when it is the only button. The icon is `None`, `Information`, `Warning` or `Error`. The message text can be selected and copied.

Button labels come from `Strings.OK`, `Strings.Cancel`, `Strings.Yes` and `Strings.No`. Set them at startup to translate them.
The dialog sizes a short message to its contents, including its icon and buttons. Longer messages wrap at a readable width.
A wider row of translated button labels can increase the preferred width within the room the system provides.
In a short window the message scrolls above the buttons, so the actions stay reachable.

## File dialogs

`OpenFileDialog` and `SaveFileDialog` show the system's own file chooser above a shown window, which is blocked the same way while it is open.

Start the chooser from an action on the shown owner. The example displays the chosen path, which is where you
would start application I/O. Cancellation leaves the rest of the application unchanged.

```csharp
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var app = new Application();
        var open = new Button { Text = "Open database" };
        var status = new Label();
        using var window = new Window
        {
            Title = "Choose a file",
            Controls = [new StackPanel { Controls = [open, status] }],
        };

        open.Click += async (_, _) =>
        {
            var result = await OpenFileDialog.ShowAsync(window, new OpenFileOptions
            {
                Title = "Open database",
                Filters = [new FileDialogFilter("SoloDB databases", "*.solodb")],
            });

            status.Text = result.IsSuccess ? $"Chosen path: {result.Value}" : result.Error switch
            {
                OperationCanceledException => "No file chosen.",
                PlatformException failure => $"The file chooser failed. {failure.Message}",
                Exception failure => failure.Message,
            };
        };

        var run = app.Run(window);
        if (!run.IsSuccess) Console.Error.WriteLine(run.Error.Message);
        return run.IsSuccess ? 0 : 1;
    }
}
```

- `OpenFileDialog.ShowAsync` returns one path; `ShowMultipleAsync` returns one or more.
- `SaveFileDialog.ShowAsync` returns the path to save to, and accepts a `SuggestedName`.
- When the user cancels, the result holds an `OperationCanceledException`; when the system fails, a `PlatformException`. A path is never null.
- A window has one file dialog open at a time.
