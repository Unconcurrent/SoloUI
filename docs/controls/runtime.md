# Application and control runtime

Create and configure one `Application` on the thread that will run it. Its constructor does managed setup. `Run`
acquires the selected desktop backend, prepares essential fonts, shows the main window and runs until that window closes.
On Windows use an STA UI thread. Put `[STAThread]` on a C# entry point so the thread can host native file dialogs and
OLE drag and drop. Windows uses per-monitor DPI awareness for the application's native windows.
On macOS, call `Run` on the process main thread. AppKit provides the native title bar, file chooser sheets, and
backing scale. `DesktopBackend.Auto` selects AppKit on macOS. The minimum operating system follows
[.NET 10 support](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md) for Intel and Apple silicon.

Disposing an application before `Run` abandons its setup without pumping its dispatcher. After `Run` returns,
dispose the application on its owning thread. Use `using` or dispose it in a `finally` before that thread exits.
An undisposed application keeps the process slot. After disposal, the host can create and run a fresh
`Application` in the same process. The new application follows the same platform thread requirements.

```csharp
using var application = new Application();
using var window = new Window { Title = "Documents" };
var available = new Label { Text = "Three documents available." };
var open = new LinkLabel { Text = "Open help", ShowNewWindowIndicator = true };
var status = new Label();
open.Click += async (_, _) =>
{
    var launched = await application.OpenUrlAsync(new Uri("https://example.com/help"));
    status.Text = launched.IsSuccess ? "The system accepted the request." : launched.Error.Message;
};
window.Controls.Add(new StackPanel { Controls = [available, open, status] });

var result = application.Run(window);
if (!result.IsSuccess)
{
    Console.Error.WriteLine(result.Error.Message);
}
```

A `LinkLabel` is an underlined text action. Click it, or focus it with Tab and activate it with Enter or Space.
Its default color follows the theme, and `Enabled = false` makes it unavailable. Put the local action or external
URL request in its `Click` handler. Set `ShowNewWindowIndicator` to show the external-link icon beside the caption.
It defaults to `false`. The caption and icon share the same action. A successful `OpenUrlAsync` result means the system accepted the request.

## Retained offscreen content

Once a window is shown, `window.CreateOffscreenContent(content, viewport)` attaches a detached control tree to an
in-memory presentation. The viewport is an ordinary control in that window; its arranged size and scale set the
offscreen area. This uses the same retained layout, damage and raster loop as visible content, including completed
terminal paint notifications, and idle content draws nothing. It creates no native window and cannot receive focus,
pointer input or native surface services.

Keep the returned `OffscreenContent` while the tree should run offscreen. Dispose it before adding its `Content`
to an ordinary container. Presentation disposal detaches without disposing the tree; the caller still owns the
controls and their resources. Window retirement or direct disposal of the content also retires its presentation.
Use this for an automation terminal that must continue laying out and painting while another tab receives input.

## Page history

Put a `NavigationHost<TRoute>.View` in the window or pane that owns the history. For a local page built synchronously,
give `FromFactory` a function that creates a fresh detached page for the route on the UI thread. Call `NavigateAsync`
once the view is shown.

```csharp
using var history = NavigationHost.FromFactory((int recordId) =>
    new Label { Text = $"Record {recordId}", Name = "Heading", TabStop = true });
history.View.Dock = Edges.Fill;
window.Controls.Add(history.View);

// In a Click handler, after the window is shown:
var move = await history.NavigateAsync(42);
if (!move.IsSuccess)
{
    status.Text = move.Error.Message;
}
```

Use `GoBackAsync` and `GoForwardAsync` for application commands. Update their enabled state from `CanGoBack` and
`CanGoForward` in `HistoryChanged`. A successful result carries `true` when a page committed and `false` when a
bound or retired request made no move. A failed visit keeps the current page and any Forward entries.
If a lifecycle callback fails after the new page commits, the move still succeeds and the application receives
`ActionFailed`.
A synchronous factory exception is returned in the failed result. For async preparation, use the two-argument
presenter passed to the constructor. Honor its cancellation token and return a detached page or a failed result.
The host retires work when a newer request takes over or its showing ends. Give focus targets stable `Name` values such as a catalogue record key.
Back and Forward can restore that target in a rebuilt page. The Component Showcase Navigation page has a working catalogue.

An unhandled Browser Back or Browser Forward key goes to the nearest history view around keyboard focus.
An auxiliary mouse button uses the history view beneath the completed press. At a history bound, the cursor and
focus stay put. Shortcuts, controls, grabbing popups and modal windows keep their ordinary input handling.

A derived `Window` can override `OnToolTipInput` to present hover hints inside its client area instead of opening the
standard delayed popup. The hook receives the current hovered control, its logical window position and a pressed
button on pointer down (`None` otherwise); wheel input preserves the current hit under a stationary pointer. Return
`true` when the window handled presentation, including dismissal with a null hit. Return `false` to use the normal
popup behavior.

A derived `Window` can override `BeforeButtonInput` to observe state before a key or pointer-button route, including
input handled by child controls. Return a callback to compare the resulting state after successful routing and
default actions. The event arguments are borrowed for the override call; copy any values the callback needs. A
failed or retired route discards the callback.

For a painted overlay that should not intercept the pointer, override `IsPointerTransparent` in the custom control.
Hit testing then passes through that control and every descendant. Keep the subtree decorative; this does not change
layout, painting or keyboard focus.

## Platform services

Read desktop capabilities and invoke clipboard, URL and native dialog services on the running UI thread. A capability
describes backend support. Each invocation reports its own outcome. Clipboard writes succeed when the offer is accepted.
A reader already transferring that offer keeps its data if the application offers different text. On Wayland, offering
text requires keyboard focus and a usable recent key or button serial on the seat. A successful Wayland write means the
backend issued the request. While the compositor's selection is being checked, another write can return a typed refusal.
A portal disconnection completes pending requests with a typed failure. A later explicit request can connect again.
Wayland refuses application requests to position top-level windows.
A window state getter and its change event report confirmed configuration. The setter records the requested state.

A Wayland drag may transfer data with a negotiated Move while the source receives successful
`DragEffects.None`. The completion event can also follow target refusal. The source keeps the original data
when delivery cannot be confirmed. A completed Copy still reports `DragEffects.Copy`.

Use the same `ValueTask` event path in handwritten and generated code. A synchronous handler can return `default` after
finishing its work. An asynchronous handler awaits or returns its actual operation so the owning action can remain busy
for its lifetime. Built-in action failures use the application error popup unless `Application.ActionFailed` handles them.

Window shortcuts receive `ActivationEventArgs` with the same `InvocationContext` as a pointer- or key-driven action.
Forward that value to `Press.InvokeAsync` or to a popup that needs the initiating input. The short `Popup.Open(anchor)`
form uses the currently executing input callback. After an await, use `Popup.Open(invocation, anchor)` so a
grabbing popup can validate the original input. For a button that opens and closes an anchored popup, use
`Popup.Toggle(invocation, anchor)` or `Menu.Toggle(invocation, anchor)`. SoloUI closes the current showing when the
same trigger is activated again. An expired or missing invocation is refused without changing the showing.
Keep `Open` for code that explicitly shows or moves the popup.

Custom controls adopt parts through `Composition`. For a drag, adopt a `DragBehavior`, call `RegisterDrag` in the
pointer-down delivery, then call `TryClaimDrag` when `OnDragThreshold` is offered. Change the item only after the claim
succeeds. Handle `OnDragEnded` to commit on release or restore state on cancellation. On a touch screen the same
behavior starts from a finger held still on the control for half a second; a finger that moves sooner scrolls instead.
A drag and drop held near an edge of a scrolling area scrolls that area, faster the nearer the edge, so the drop can
reach content that is out of view; an area already at its end passes the scrolling to the area around it.
On Windows the system's own drag follows only the mouse, so a drag begun by a finger is carried between the windows
of the application and cannot be dropped into another program; on Wayland and in the browser nothing differs.
A second finger, Escape, or the application losing the foreground cancels it. The Windows finger path has been
exercised through its shared drag logic but not yet run on a touch screen.

A control's immutable design table describes the same properties and collections used by application code. Use
`IDesignValue` to read, set and reset live values and `IDesignItems` to edit ordered content. Persistence reads
declared values, including values that explicitly equal the default. Generated bindings have their own subscription
identity so removing one leaves handwritten subscriptions in their original order.
