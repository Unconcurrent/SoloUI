# Menus

A `MenuBar` sits at the top of a window and opens a `Menu` from each title. A `ContextMenu` opens for a control when you right-click it.

```csharp
var save = new MenuItem("&Save") { Shortcut = new Shortcut(Key.S, KeyModifiers.Primary) };
save.Click += async (_, _) => await document.SaveAsync();

window.Controls.Add(new MenuBar
{
    Controls =
    [
        new MenuItem("&File")
        {
            Submenu = new Menu { Controls = [new MenuItem("&New"), save, new Separator(), new MenuItem("&Quit")] },
        },
    ],
});
```

## Items

- `Text` is what the item says. Put `&` before the letter that opens it from the keyboard, such as `"&Save"`; write `&&` for a real ampersand.
- `Submenu` makes the item open another menu instead of running `Click`.
- `Checked` shows a check mark. Change it in your `Click` handler.
- `Shortcut` is shown at the end of the item. For items under a window's `MenuBar` the shortcut also works without opening the menu: pressing it runs the same `Click`. `KeyModifiers.Primary` means Ctrl on Windows and Linux and Command on macOS.
- A disabled item (`Enabled = false`) is greyed and skipped.

Choosing an item starts its `Click` with the captured invocation. The menu chain closes while the command is pending.

## The keyboard

- Alt, or F10, moves into the menu bar and underlines the access letters; Alt with a letter opens that menu directly.
- Up and Down move through the items, Home and End jump, and a letter chooses its item.
- Right opens a submenu and Left closes it. At the bar or the root of an open bar menu, Left and Right move between titles.
- Enter or Space chooses; Escape closes one menu, and once more leaves the bar.

Resting the pointer on an item with a submenu opens it after a moment. Clicking the same title or submenu opener again
closes its showing. Moving to another title switches the menu without sending focus back to the window.

## Context menus

```csharp
var remove = new MenuItem("&Delete");
remove.Click += (_, e) => selectedFiles.DeleteAsync(e.Invocation);
var menu = new ContextMenu { Controls = [remove] };
menu.Opening += (_, e) =>
{
    e.Cancel = !selectedFiles.Any;
    return default;
};
fileList.ContextMenu = menu;
```

The menu opens at the pointer on a right-click, or at the control for the Menu key and Shift+F10. Repeating the same context gesture on its opener closes the existing menu without running `Opening` again.
In `Opening` you can fill or change the menu, or set `Cancel` to keep it closed. One menu can serve several controls. Capture `SourceControl` before awaiting work because it belongs to the current showing. The creator disposes the menu when it is finished with it.

Text editors supply a context menu with their real Cut, Copy, Paste, Undo and Select All operations when no custom menu is assigned. Applications can handle built-in failures with `Application.ActionFailed`.

## Menus for rows and cells

Set `ItemContextMenu` on an item view to choose a menu for the row, cell, node or tile under the pointer or keyboard focus. Return null to use ordinary context menus. The view keeps its selection. A reusable menu stays owned by the application.

```csharp
var open = new MenuItem("Open");
var itemMenu = new ContextMenu { Controls = [open] };
fileList.ItemContextMenu = target => target.Key.HasValue ? itemMenu : null;
itemMenu.Opening += (_, e) =>
{
    open.Enabled = e.ItemTarget?.Key is long key && files.CanOpen(key);
    return default;
};
open.Click += async (sender, e) =>
{
    var target = e.ItemTarget;
    if (target?.Key is long key && target.TryResolve(out _))
    {
        await files.OpenAsync(key);
    }
};
```

Capture `ItemTarget` before awaiting. The target follows the original keyed item through reorder and can be resolved again when a command needs the live view. Tree targets expose the node. Table cell targets expose the column and its bound field when available.
