# WebView

`WebView` embeds an interactive document with an available system engine. On Windows the control uses the Microsoft Edge WebView2 Evergreen Runtime. The Windows package supplies the native loader. macOS uses the system WKWebView. On Linux, both native Wayland and X11 use the distribution's WPE WebKit 2.54 or later with WPEPlatform support. Install that runtime and its dependencies through the distribution package manager. The SoloUI package loads the installed engine. A host without a supported engine reports `WebViewStatus.Unavailable`. Observe `StatusChanged` to offer Retry or a separate Open in browser action.


The Browser provider hosts inline HTML in the browser engine through the same `WebView` control. Use `DataMode.Persistent`, `AllowPageDrops = false` and `LoadHtmlAsync` after Ready. Its document shares the page origin and website data. Ephemeral sessions and page drops report Unavailable; external navigation and history requests return NavigationRefused. `ReloadAsync` reloads the submitted inline HTML. `ExecuteScriptAsync` runs in that document. Placement, clipping, focus, hide and disposal follow the owning SoloUI showing. This route does not provide a desktop engine or an operating-system browser session.

```csharp
var page = new WebView
{
    Dock = Edges.Fill,
    Source = "https://example.com/",
    DataMode = WebViewDataMode.Ephemeral,
};
window.Controls.Add(page);
```

`Source` can be set before showing the window. For direct requests, wait until the engine is Ready and use `NavigateAsync`, `LoadHtmlAsync`, or the history commands. Their return values describe submission. `NavigationChanged` reports document completion, history and failures. A refused address is available through `Navigation.Failure.NavigationAddress`, separately from the engine's current document address. Hiding or moving the same live view preserves its navigation snapshot. Engine retirement clears it before any replacement opens.

Use `NavigationStarting` to decide synchronously whether to admit an address. `NewWindowRequested` lets the application choose where to open a requested link. The stock page dialog belongs to the showing that received the request. To answer it in the application, handle `PageDialogRequested`, set `Handled` and provide the answer. Use the request's owner and cancellation token for any custom UI.

Keyboard focus follows the active view. Register an application shortcut normally and call `ReserveShortcut` for combinations that must reach the window while the page has focus. Normal page editing belongs to the engine.

Native children fit inside their effective rectangular clip and draw above managed content in that rectangle. Place controls that should overlap a native child in a native popup or dialog. Focus and page input follow the effective clip and normal modal admission. Hiding a view preserves its live document. Closing the showing or disposing the control releases the engine.

Component Showcase's WebView page demonstrates two independently owned views, a scrolling viewport, history and ordinary window input.

On Linux, Tab and Shift+Tab traverse page controls and return to the surrounding SoloUI window at a document boundary. HTML select elements open an owned SoloUI menu, with mouse selection and the usual arrow, Enter, and Escape keys. Page cursors use the ordinary SoloUI cursor path.

WPE WebKit 2.54 does not expose a public API for delivering external desktop drag data to a composed page. Both values of `AllowPageDrops` therefore leave external page drops unavailable on this provider. Use an HTML file input for a page-owned file choice, or use `AllowDrop` and `DragDrop` on a SoloUI control for data the app handles itself.
