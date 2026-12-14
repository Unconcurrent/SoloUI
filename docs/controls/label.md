# Label

Use `Label` to display text. It fits its text by default, inherits its font and foreground colour, and has a transparent background unless you set `BackColor`. Its default padding is zero horizontally and the theme spacing unit vertically, keeping its text flush with neighbouring controls. Set `Padding` to change it.

```csharp
new Label
{
    Text = "Choose an album to see its tracks.",
    Wrapping = TextWrapping.Wrap,
    Size = new(280, 0),
    Padding = new(8),
};
```

`HorizontalTextAlignment` and `VerticalTextAlignment` accept `Alignment.Start`, `Center` or `End`. They default to `Start`. Set `Wrapping` to `Wrap` for multiple lines, or `Trimming` to `CharacterEllipsis` to shorten text at the available width. Padding reduces the area available for text.

For long, plain text, a start-aligned label with a finite width can stop shaping once the line fills the available space. Give a wrapped label a finite height to bound the number of rows it lays out. An unconstrained single line needs its full advance for sizing. SoloUI caches advances at word boundaries so appending text can reuse the unchanged prefix.

`TextChanged` runs after the source changes and every view has received the change. Its handlers read current `Text`. Assigning equal text raises no event. Subclasses can override `OnTextChanged` to handle the change before subscribed handlers.

Drag across text to select it, including across neighbouring labels, double-click a word, or triple-click a visual line. Ctrl+A selects the active scope. Ctrl+C copies the selected slices in reading order, including text hidden by ellipsis. Selecting text gives the originating label focus without adding a Tab stop. Moving content focus within that surface clears the selection. A popup or window deactivation keeps it and uses the theme's inactive colour.

Use `SelectionBoundary` to limit or disable selection. An ordinary click on a label still reaches an activating container; a selection gesture participates in the surface's normal gesture arbitration.

Most apps use string `Text`. When two views should display the same live content, pass one `TextDocument` to their constructors. Each label keeps its own layout, and setting either label's `Text` updates the shared document.

```csharp
var document = new TextDocument("Ready");
var caption = new Label(document);
var details = new Label(document) { Wrapping = TextWrapping.Wrap };
```

Subscribe to `Window.TextSelectionChanged` or `Popup.TextSelectionChanged` to observe the whole surface selection. `GetSelectedText()` returns its current copyable string. Keep that string if your handler needs it after an await.

The showcase page includes alignment, wrapping, trimming, disabled text and a selectable action.
