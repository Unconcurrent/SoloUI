# Actions and choices

Use `Button` for an action, `ToggleButton` for an action with a persistent on or off state, and `Toolbar` for a row of actions. A toolbar can include `Separator` and `Toolbar.Spacer`. When space runs out, the toolbar moves trailing actions into its overflow menu. Selecting an overflow item calls the original action with the overflow presenter's invocation. Its checked and busy behavior still belongs to the original control.

Set `Button.Icon` to add artwork to the caption or show an icon by itself. For example, `new Button { Text = "Play", Icon = Lucide.Get("play") }` uses a bundled icon. The Virtual Views Component Showcase page also shows icon-only Play buttons. See [Images and icons](media.md) for importing artwork.

`CheckBox` supports an optional indeterminate value. `RadioButton` groups options by their immediate parent. Check one option to clear its siblings, and use the arrow keys to move within the group. A `Toggle` is a binary setting. A `Slider` stores its endpoints, value and step sizes as `double`. It responds to dragging and to arrows, Page Up and Page Down, Home and End.

The Virtual Views page uses separate outline and filled hearts for its Like checkbox. See [CheckBox state artwork](checkbox.md) for the icon and color declarations.

An editable `ComboBox` retains the committed choice in `SelectedItem` while the user changes its `Text` draft. The dropdown filters against that draft. Moving its highlight leaves the committed choice intact until a row is selected. Call `CommitAsync` when applying a form and use its typed result to update the field and application state.

Click anywhere in the full-height trailing button to open the dropdown. Ordinary
typing at the end of an editable draft can complete a choice. The field searches
in item order, first with ordinal case sensitivity and then ignoring case. It
keeps your entered prefix and selects the suggested suffix. Typing replaces
that suffix, and Backspace or Delete removes it. Marked and ranged input-method
edits retain their normal composition behavior.

`Cancel()` restores the committed choice and closes suggestions. Applying that
cancelled draft reports cancellation until the editable text changes or you
explicitly choose an item. Focusing the field or opening suggestions leaves the
draft cancelled. When the same control is used as an `ICellEditor<string>`,
cancelling the explicit draft leaves it abandoned until the caller initializes
the next session through the editor's `Value`.

```csharp
var language = new ComboBox { Editable = true, Items = ["English", "Romanian"], SelectedIndex = 0 };
var result = await language.CommitAsync();
language.ErrorText = result.IsSuccess ? string.Empty : result.Error.Message;
```

For record choices, supply a display selector and a unique stable key. Labels may repeat.

```csharp
var warehouse = new ComboBox();
var choices = warehouse.BindItems(warehouses, item => item.Name, item => item.Id);

choices.ReplaceItems(refreshedWarehouses);
if (choices.TryGetSelectedItem(out var selected))
{
    // Use the selected warehouse record.
}
```

Refreshing the binding retains the committed record by key, even after its label changes or it moves. Removing the key clears the choice. The editable field keeps its draft while refreshing, and applying unchanged committed text keeps the same record when labels repeat. Assigning `Items` directly ends the typed binding and switches to string choices.

The **Contact form**, **Menus**, and **Preview settings** pages in Component Showcase show these controls working together.

## BreadcrumbBar

Set `Segments` from the root to the current location. The last segment remains visible. When space is limited, open the leading ellipsis to find hidden ancestors. On the keyboard, focus the ellipsis and press Enter, Space, or Down. Escape closes the menu and returns focus to the ellipsis.

Each segment carries a distinct application key. Captions can repeat. Handle `SegmentInvoked` to navigate using the key, then update the route after navigation. The Component Showcase TreeView page uses its actual folder objects as keys.

```csharp
var path = new BreadcrumbBar
{
    Segments = [new BreadcrumbSegment("docs", "Documents"), new BreadcrumbSegment("notes", "Notes")],
};
path.SegmentInvoked += (_, e) => NavigateTo(e.Segment.Key);
```

## A validated form with a live preview

Pass one `TextDocument` to the editor and the read-only Label. Each view has its own layout. The preview follows
committed text automatically. The Save action validates a captured draft and marks that text as saved only on
success. The window refuses close requests during Save. After Save settles, close again. Closing with different
text asks whether to discard it. A failed confirmation keeps the window open.

```csharp
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var app = new Application();
        const string initialName = "Ada";
        string savedName = initialName;
        var document = new TextDocument(initialName);
        var name = new TextBox(document) { Placeholder = "Display name" };
        var preview = new Label(document);
        var save = new Button { Text = "Save" };
        var status = new Label();
        using var window = new Window
        {
            Title = "Edit your profile",
            Size = new(480, 300),
            Controls =
            [
                new StackPanel
                {
                    Dock = Edges.Fill,
                    Padding = new Thickness(16),
                    Controls = [new Label { Text = "Display name" }, name, preview, save, status],
                },
            ],
        };

        save.Click += async (_, _) =>
        {
            string draft = name.Text;
            var result = await SaveNameAsync(draft);
            if (result.IsSuccess) savedName = draft;
            if (name.Text != draft)
            {
                status.Text = "There are unsaved changes.";
                return;
            }
            name.ErrorText = result.IsSuccess ? string.Empty : result.Error.Message;
            status.Text = result.IsSuccess ? "Saved." : "Correct the name and try again.";
        };

        window.Closing += async (_, request) =>
        {
            if (save.Press.IsBusy)
            {
                request.Cancel = true;
                status.Text = "Save is still in progress.";
                return;
            }

            if (name.Text == savedName) return;
            var answer = await MessageDialog.ShowAsync(window, "Discard the unsaved name?", new MessageDialogOptions
            {
                Title = "Unsaved changes",
                Buttons = MessageDialogButtons.YesNo,
            });
            request.Cancel = !answer.IsSuccess || answer.Value != DialogResult.Yes;
            if (!answer.IsSuccess) status.Text = answer.Error.Message;
        };

        var run = app.Run(window);
        if (!run.IsSuccess) Console.Error.WriteLine(run.Error.Message);
        return run.IsSuccess ? 0 : 1;
    }

    private static async ValueTask<Result<Exception>> SaveNameAsync(string draft)
    {
        // Simulate an asynchronous application save.
        await Task.Yield();
        return string.IsNullOrWhiteSpace(draft)
            ? new Result<Exception>(new ArgumentException("Enter a display name."))
            : new Result<Exception>();
    }
}
```

Clear the name and click Save to see the validation error. Enter a name and save it. Change the name once more and
close the window. Choose No to keep the draft, or Yes to discard it.

## SplitButton

Use a `SplitButton` when one action is the default and related alternatives belong in a menu. The main segment uses ordinary `Button` activation. Click it or press Space or Enter while focused to raise `Click`. Select the trailing chevron or press Alt+Down to open the owned `Menu`. Escape and outside dismissal use the standard menu behavior.

```csharp
var save = new SplitButton
{
    Text = "Save",
    Menu = new Menu { Controls = [new MenuItem("Save as…")] },
};
```

With no `Menu`, the trailing segment is hidden. An assigned menu belongs to that button until replaced or cleared. Replacement closes the old menu. Disposing the button disposes its assigned menu.
