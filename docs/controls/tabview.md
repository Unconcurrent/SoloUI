# TabView

A `TabView` shows one page at a time and a row of tabs above it to switch pages. Each `TabPage` has tab text, optional artwork in `Icon`, and one control as its content.

Set `HeaderAppearance` when creating the view to supply gradient faces for inactive, hovered and selected tabs. The appearance can set the face insets, outline, corners and selection line. It keeps the same tab hit regions, close buttons, keyboard focus and overflow.

```csharp
var tabs = new TabView
{
    Pages =
    [
        new TabPage { Text = "General", Content = generalSettings },
        new TabPage { Text = "Advanced", Content = advancedSettings },
        new TabPage { Text = "notes.txt", Icon = Lucide.Get("pencil"), CanClose = true, Content = editor },
    ],
};
tabs.SelectedIndexChanged += (_, _) => { ShowStatus(tabs.SelectedPage?.Text); return default; };
```

The Component Showcase's TabView page shows a Lucide icon on the closable Edited tab. The overflow list displays the same artwork. See [Images and icons](media.md) for bundled and imported artwork.

The first page you add is selected. `SelectedIndex` and `SelectedPage` tell you which page shows; `SelectedIndexChanged` runs whenever the shown page, or its position among the tabs, changes.

## Switching pages

- Click a tab. The page shows at once.
- Ctrl+Tab and Ctrl+PageDown show the next page, Ctrl+Shift+Tab and Ctrl+PageUp the previous one, from anywhere inside the view.
- When tabs extend beyond the strip, the trailing chevron opens a list of pages. Click it or press Alt+Down with focus on the strip, then choose a page to bring its tab into view.
- With focus on the strip, Ctrl+W requests to close the selected closable tab. Confirmation and successor selection work the same way as for pointer close.
- With the tab row focused, Left, Right, Home and End move between tabs. A short mark inside the selected tab shows that the header has keyboard focus. If the selected tab is clipped, the mark appears on the overflow button.

Pages you don't see keep everything in them, such as typed text and scroll positions.

## Closing pages

A page with `CanClose` has a small close button on its tab, shown on the selected and the hovered tab. Clicking it, or clicking the tab with the middle button, first asks `TabClosing`; set `Cancel` there to keep the page, for example to ask about unsaved changes:

```csharp
tabs.TabClosing += async (_, e) =>
{
    var answer = await MessageDialog.ShowAsync(window, "Save changes?", new MessageDialogOptions { Buttons = MessageDialogButtons.YesNoCancel });
    e.Cancel = answer.IsSuccess && answer.Value == DialogResult.Cancel;
};
```

Then the page is removed and `TabClosed` runs. The page is not disposed, so you can add it again or dispose it yourself.

## Many tabs and reordering

When the tabs don't fit, the tab row scrolls with the mouse wheel, and the selected tab always scrolls into view. Vertical page-scroll requests keep their vertical direction and continue to an enclosing scroller. Drag a tab sideways to move it. Press Escape while dragging to put it back. From code, use `Pages.Move(from, to)`.
