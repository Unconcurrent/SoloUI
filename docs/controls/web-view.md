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

Component Showcase's WebView page demonstrates two independently owned views, a scrolling viewport, history and ordinary window input. Choose **Open video** to stream a local MP4 or WebM file, then drag the player's seek handle. The play badge also comes from an application stream.

## Link to a stream

Register resources on the owning view before calling `LoadHtmlAsync`. The returned addresses work in inline HTML, including images, stylesheets, media elements, download links and script requests. Keep each registration alive as long as the document may use it. Loading HTML completes well before the last media request.

```csharp
var picture = page.RegisterResource(new MemoryStream(pngBytes), new("image/png"));
var movie = page.RegisterResource(
    () => new ValueTask<Stream>(File.OpenRead(moviePath)), new("video/mp4"));
var report = page.RegisterResource(
    token => OpenReportAsync(token),
    new("application/pdf") { FileName = "report.pdf", OneTime = true });

page.ResourceFailed += (_, error) =>
{
    status.Text = error.Exception.Message;
    return default;
};

var loaded = await page.LoadHtmlAsync($"""
    <!doctype html>
    <img src="{picture.Url}" alt="Cover">
    <video controls preload="metadata" src="{movie.Url}"></video>
    <a download href="{report.Url}">Save report</a>
    """);
```

`OpenReportAsync` here returns `ValueTask<Stream>`. Return a fresh readable stream each time. A factory runs once per request, including metadata requests and seeks. SoloUI disposes each result when the request ends. On desktop the factory runs on a worker thread. On the browser target use asynchronous I/O and keep synchronous work short.

- SoloUI owns a directly registered stream until the registration or view is disposed. A seekable stream serves independent ranges from byte zero. A directly registered sequential stream is single use. Supply a factory for repeated sequential reads.
- Seekable sources answer single byte ranges with 206, including suffix and open-ended ranges. Invalid, multiple or unsatisfiable ranges return 416. Sequential sources return the complete stream from its current position with 200. Set `Length` if you know how many bytes remain. For repeated video seeks supply a seekable source and leave `OneTime` off.
- A one-time registration expires after the first GET. HEAD does not consume it. Set `FileName` to request an attachment and suggest a download name. The engine and host determine the save experience.
- Call `movie.Dispose()` to revoke one address and cancel outstanding requests. Disposing the view revokes every address. Links are random, scoped to the view and intended for trusted inline documents. A new inline document in the same view can reuse a registration until you revoke it. Never give a document access to a resource it should not read.
- An unknown or revoked address returns 404. An opening failure returns 404 for a missing file or directory and 500 for other failures. `ResourceFailed` reports the URL and original exception on the UI thread. A read failure after headers have been sent interrupts the body.

### Host requirements

On Windows, WebView2 reads an IStream on an engine thread. Provide a stream that supports synchronous reads. A delayed read can complete without blocking the UI. Microsoft [requires the content to be available when the request deferral completes](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2webresourceresponse). Use a completed source for reliable playback. A producer that keeps appending indefinitely has no such guarantee.

macOS uses a WKURLSchemeHandler. Linux uses a WPE URI scheme with a GInputStream and a bounded socket. Media formats depend on the installed engine and codecs. Cancellation reaches token-aware factories when the host reports a stop, when the view replaces its document, or on revocation. WebView2 and WPE do not provide a per-request stop callback while an opening factory is still pending. A synchronous read already in progress cannot be interrupted by a token alone.

For browsers, serve the `soloui-*.js` files together over HTTPS or localhost. Permit service workers and reserve the `soloui-resource/` path beside those scripts. The worker controls only the resource documents under that path. The containing application keeps its own worker scope. A script inside the embedded document forwards explicit fetch aborts while headers are pending. Ordinary inline pages with no registrations continue to use `srcdoc`. Use absolute URLs for external assets in a stream-backed document, since its base address is inside the worker scope.

On Linux, Tab and Shift+Tab traverse page controls and return to the surrounding SoloUI window at a document boundary. HTML select elements open an owned SoloUI menu, with mouse selection and the usual arrow, Enter, and Escape keys. Page cursors use the ordinary SoloUI cursor path.

WPE WebKit 2.54 does not expose a public API for delivering external desktop drag data to a composed page. Both values of `AllowPageDrops` therefore leave external page drops unavailable on this provider. Use an HTML file input for a page-owned file choice, or use `AllowDrop` and `DragDrop` on a SoloUI control for data the app handles itself.
