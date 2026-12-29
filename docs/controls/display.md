# Display controls

`Label` shows selectable text. Small-text controls use the current theme's SmallFont. An explicit Font on the control or an ancestor takes precedence; otherwise the nearest control type's font default wins, then the theme font. Font and foreground are resolved even before attachment, using the same EffectiveTheme as layout and painting. Setting Font to null clears an explicit request. See [Label](label.md) for wrapping, trimming and selection.

`Separator` draws a theme Border line. Horizontal separators stretch across a row with spacing above and below. A vertical separator is 16 logical units long with spacing at its sides. It never takes focus or input.

`ProgressBar.Value` is a fraction from zero through one. `IsIndeterminate` shows a travelling quarter-width segment. Its UI timer runs only while the indicator is visible on a shown, non-minimized surface. A determinate bar does not animate. Both modes are four logical units high before padding; place descriptive text in a separate Label.

```csharp
var progress = new ProgressBar { Value = 0.4 };
var status = new StatusBar
{
    Dock = Edges.Bottom,
    Controls =
    [
        new StatusBarSegment { Text = "Ready" },
        new StatusBarSegment { Text = "Online", HorizontalAlignment = Alignment.End },
    ],
};
```

StatusBar contains real controls. StatusBarSegment is a selectable, vertically centred small-text label with ellipsis trimming. End-aligned segments keep their place at the right; leading text shrinks first. Stretch segments share spare space. Each segment can have a tooltip.

Every control has `ToolTipText` and `ToolTip`. The latter accepts custom content and takes precedence over plain text. After the pointer rests for 500 ms, an informative popup appears. Disabled controls can explain how to make their action available while remaining inactive. Moving, leaving, pressing, scrolling, typing or deactivating the window hides it. A tooltip never takes focus or input, even when its custom content would normally be selectable.

A custom tooltip belongs to one host and must be detached when assigned. It detaches between showings and is reused. Replacing it releases the old content without disposing it. Disposing its host disposes the current tooltip content.

Each showing borrows the host's tooltip content. If attachment or opening fails, the showing is retired and the content detaches. A platform refusal reaches the application's `ActionFailed` handler or the default error popup.

`TitleBar` is inserted automatically as private window chrome when the desktop supplies no title bar. It shows Window.Icon and Window.Title, with caption buttons that never take focus. Drag the caption to move the window; double-click to maximize or restore. Its optional Content replaces the caption text. Fullscreen removes client chrome. Maximized windows retain the caption but have no resize edges.

On Linux the client caption follows the available desktop button layout. KDE Breeze uses the desktop caption palette across the band, with a window icon for the compositor menu where available. Plain and tabbed captions share the same controls.

Window.State reads the last confirmed native state. Setting it asks the desktop to change state; StateChanged runs only after confirmation. Native window-menu requests are optional and may be refused by the desktop. Normal content layout excludes the private caption.

Maximized windows respect the desktop work area, including taskbars, panels and docks. A styled Windows caption uses the work area's exact outer bounds because the application paints the whole frame. Restoring returns to the previous normal bounds.

Initialize `Window.CaptionBackgroundGradient` with a `RelativeLinearGradient` to paint a window's hosted caption band. The endpoints are fractions of the complete band bounds, so repainting part of the band uses the same colors as a full frame. On supported Windows frames the gradient continues behind the hosted buttons, including when the brush is translucent. The buttons use the corresponding Windows window commands and caption hit codes.

Use `PaintBox` for custom synchronous drawing; see [Canvas](../drawing/canvas.md). The showcase has a page for each display control and for images, icons and drawing operations.

`StatusBar.DesignInfo` exposes the ordinary `Controls` collection. `TitleBar.DesignInfo` exposes the optional `Content` slot. Caption buttons remain private. Custom containers declare their own named collections or slots in an immutable design table extending the base table.

The showcase's **Text selection** page composes a custom note from `Visuals.Box` and `Visuals.Text`. The note and the adjacent label share a bounded reading scope. It uses `Window.TextSelectionChanged` and `GetSelectedText()` to preview the same text as Copy. When awaiting work on the selected text, capture that text and the range revision first, then apply the result only if the revision still matches.

Use `Visuals.Line` for a pair of logical points and `Visuals.Shape` for a path or ellipse. A shape copies the supplied path at construction. The **PaintBox** page renders immediate drawing and composed shapes through the same canvas.

For a custom scrolling control, compose a `ScrollViewport` around the moving child and set its logical `ContentExtent`. Put headers or fixed decoration outside that viewport. The renderer can reuse pixels when the child tree moves together by a whole-pixel distance over a proven opaque, uniform backdrop. A transparent viewport can use its parent's square, opaque background `Box` when no earlier sibling overlaps it. Overlapping decoration that shows through or paints above the viewport requires a repaint.

A custom `VisualPart` may pass its own concrete type to the base constructor when its drawing always moves with its owner. The same content, style and size must produce the same local pixels after a whole-pixel move. `PaintBox` callbacks and other undeclared painters use a full viewport repaint.

A custom visible row presenter can adopt one `Rows` batch in its composition. The visual's preparation callback starts the batch and adds only visible text cells. Its paint callback draws the prepared batch through the same text renderer used by `Text`. Clear the batch if preparation or painting cannot finish.
