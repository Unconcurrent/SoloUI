# SoloUI Specification

SoloUI is a cross-platform UI library for .NET. Applications build windows from ordinary C# objects with properties, methods and events, in the style of WinForms. SoloUI draws every control itself on the CPU. Platforms provide presentation, input and system services.

This document is the design authority. Where it says **must**, the behaviour is required. Items still open are listed in the last section.

---

## 1. Scope

SoloUI is a general-purpose component library for applications such as music players, business software and developer tools. A SoloDB database browser illustrates the library readiness target (section 23); implementing that application is outside the current delivery scope.

Browser-hosted .NET WebAssembly is a production target with the same feature and performance requirements as desktop. See the [browser consumer](apps/SoloUI.BrowserConsumer/README.md).

[Control descriptions](docs/control-descriptions.md) supply inspection, Windows UI Automation, Linux AT-SPI,
macOS NSAccessibility and browser accessibility.

Outside scope:

- right-to-left scripts and bidirectional text layout;
- HDR output;
- multithreaded rendering;
- framework-provided background loading or thread pools.

---

## 2. Foundation

- **Runtime:** .NET 10 and later.
- **Language:** C#.
- **Licence:** MIT.
- **Programming model:** retained CLR objects with properties, methods and events. No XAML, markup, CSS, binding engine, dependency-property system or virtual DOM.
- **NativeAOT:** SoloUI must build and run trimmed and under NativeAOT. Trim and AOT warnings are errors. Nothing in the framework relies on reflection.
- **Native code** is allowed only inside the platform layer (section 21). Drawing, text and image processing are managed code.
- **Managed acceleration** (`Vector<T>`, `System.Runtime.Intrinsics`, `TensorPrimitives`) is allowed anywhere.
- **Existing .NET types are reused before new ones are invented.** Public colours are `System.Drawing.Color`. Public geometry uses `PointF`, `SizeF` and `RectangleF` from `System.Drawing.Primitives`.

Third-party code:

| Purpose | Base | Licence | Use |
|---|---|---|---|
| Font reading, OpenType shaping, Unicode segmentation | OneFont | MIT or Apache-2.0 | Forked and adapted |
| PNG and JPEG decoding | StbImageSharp | Unlicense or MIT | Forked, hardened and fuzzed |
| Default UI font | Inter | SIL Open Font License | Bundled |
| Emoji | Noto Emoji (monochrome outlines) | SIL Open Font License | Bundled |
| Text symbols | Noto Sans Symbols 2 | SIL Open Font License | Bundled |
| Icons | Lucide | ISC | Bundled |
| Monospace font | JetBrains Mono | SIL Open Font License | Bundled |

Forked libraries are adapted to SoloUI's bitmap, transform and pixel formats. Any managed library may be used when it is the best candidate; licence-key-gated libraries are not used.

---

## 3. Platforms

| Platform | Versions | Architectures |
|---|---|---|
| Windows | Oldest version supported by .NET 10 | x64, Arm64 |
| macOS | Oldest version supported by .NET 10 | x64, Arm64 |
| Linux, Wayland | — | x64, Arm64 |
| Linux, X11 | Implemented after Wayland | x64, Arm64 |

Wayland requires `xdg-shell`. These protocols are used when the compositor offers them:

| Protocol | Purpose | Fallback |
|---|---|---|
| `xdg-decoration` | Title bar drawn by the system | SoloUI draws a themed title bar |
| `fractional-scale-v1` with `viewporter` | Scales such as 125% | Whole-number scales |
| `text-input-v3` | Input methods (IME) | No IME |
| `cursor-shape-v1` | Named system cursors | SoloUI loads the cursor theme |
| `pointer-gestures-unstable-v1` version 3 | Interrupt finger continuation on a recognized hold | Interrupt on new axis input and other existing cancellation events |

X11 uses XInput2 for input and XRandR for monitors and scale.

Linux testing uses the existing KDE Plasma Wayland session and X11 through XWayland. A fallback is tested by disabling the optional protocol in the client, not by installing other compositors.

Wayland gives applications no global screen coordinates and no control over window position. The portable API therefore guarantees neither: programmatic positioning is an optional capability (section 21) that applications check and that is refused explicitly where unsupported, such as on Wayland. Popups are placed relative to an anchor rectangle (section 19).

---

## 4. Object Model

```text
Application
 ├── Window
 │    └── Control tree
 └── Window
      └── Control tree
```

- **Application** owns the UI context, dispatcher, default theme, native hosts, public platform services and font subsystem. Creating or showing an externally owned managed Window does not transfer its object lifetime.
- **Window** is a top-level native window. It owns its control tree, focus, theme, interaction state, layout state, damage and window image.
- **Popup** is a native popup surface owned by a window (section 19). Like a window it is a surface root with its own control tree, focus, interaction state, layout state, damage and image; it uses its owner window's theme.
- **Control** owns ordinary properties/events, an ordered composition of primitives and at most one place in the control tree. Every control uses the same child store and traversal; only meaningful content collections and slots are publicly editable. A leaf does not expose an unrestricted child collection.
- **Container** controls, such as `Panel`, `StackPanel` and `Grid`, expose a public `Controls` collection.
- **Composite** controls, such as `ComboBox`, keep their internal parts as protected children in the same tree. One traversal, one hit test and one focus system cover everything. Applications cannot remove a composite control's internal parts.

There is one control tree per surface, a window or a popup. There are no separate logical, visual or template trees. Rendering traverses a control's background/content primitives, real children, then overlays. Primitives are not Controls. Box, Line, Shape, Text/RichText, Image and Icon use the same Canvas kernels; Rows draws prepared visible records without an object per row. Stateful behavior parts use the same public composition boundary as external controls. A document or asset can be shared without sharing its view's layout, selection or scroll.

Owning containment disposes; references do not; temporary visual/native hosting borrows. Adoption validates exclusive ownership and cycles before either owner changes. Closing a host releases its presentation but does not dispose a borrowed menu, managed root or asset. Shared managed objects belong to their creator.

### Lifecycle

- Adding a control to an attached parent **attaches** it to the window. Removing it **detaches** it.
- Detaching is not disposing. A detached control may be added again.
- Detaching clears the control's focus, pointer capture and hover state, and stops framework timers it owns, such as the caret blink.
- `Dispose` is public and non-virtual, like `Measure` and `Arrange`, so no override can skip the framework's terminal cleanup. It runs once: it marks the control as disposing before any callback, and later calls do nothing, even after a failure, so no hook is ever retried. In order it:
  1. detaches the control from its parent, delivering the detach notifications;
  2. disposes its children, last first;
  3. calls the protected virtual `Dispose(bool disposing)` with `true`, the familiar WinForms hook, now meaning only "release what this control owns"; the base implementation does nothing, so skipping or throwing in an override cannot bypass the tree cleanup;
  4. releases the framework state the control holds, such as timers, handler lists, caches and its tooltip content, and for a `Window` or `Popup` its native surface and its registration with the application, and marks it disposed. Native teardown is therefore never inside the overridable hook, so an override that throws cannot leave a native surface alive.
- Failures in these steps follow the cleanup guarantee (section 26): every step still runs, then the failure is rethrown. Using a disposed control throws `ObjectDisposedException`.

---

## 5. Threading and the Event Loop

One UI thread owns every window and control. Layout, painting and rasterization all run on it. There are no rendering worker threads.

SoloUI starts no other threads for application work. An application that needs another thread creates it and writes results back with `Dispatcher.Post`, the only thread-safe entry point. `Post` wakes the loop.

`Application.Run` installs a SoloUI `SynchronizationContext`, so code after an `await` in a UI handler resumes on the UI thread.

### Application, dispatcher and timers

```csharp
using var app = new Application();
app.UnhandledException += (s, e) => { Log(e.Exception); return default; };
var result = app.Run(mainWindow);
```

- Application construction claims its UI thread and the process application slot. It performs managed configuration only. Configure DefaultTheme, Backend, handlers and Strings before Run. Native acquisition occurs in Run. Creating another Application before the process application is disposed throws InvalidOperationException. Run releases acquired native resources on every outcome.
- Run returns Result<Exception>: success when the main window closes; expected startup/display failure retains PlatformException; unusable essential resources retain ResourceUnavailableException and the actual cause. Programming/handler failures remain exceptional through UnhandledException. Closing the main window closes the other showings. Exit asks every window to close through cancellable Closing. Run executes once on the creating thread and finishes every owed native/cache cleanup step on every outcome.
- Application.Current is the running instance or null; it is not proof of thread access or permission. Native services and live capabilities require the running phase and actual UI thread. Use posted startup work or normal handlers; no hidden worker or nested pump makes pre-Run service calls legal.
- Application implements IDisposable. Dispose before Run releases managed setup and available unreported pending-setter failures once, without pumping or waiting for arbitrary work. It does not repeat failures already delivered to the caller. Queued SoloUI-context continuations stop, while user work that left that context may continue. Dispose releases the process claim after teardown. A desktop host can then construct another Application on a thread supported by its backend. While Run is active or finishing, use Exit or CloseAsync to request closure and wait for Run to return before calling Dispose. Repeated disposal on the owning thread has no effect. Creator-owned unshown controls and assets remain the creator's responsibility.
- Backend selection is configured before Run. Auto follows the native session; a broken advertised Wayland endpoint does not silently switch to X11. Display loss ends Run, while service-provider loss completes affected requests and permits explicit retry without replaying an operation that may already have been accepted.
- `Dispatcher.Post` accepts an `Action` or a function returning `ValueTask`. It is the only thread-safe entry point; exceptions from posted work go to `UnhandledException`. `Dispatcher.CheckAccess()` tells whether the caller is on the UI thread.
- `UITimer` is the framework timer, owned by a control, including a `Window`, with `Interval`, `Start`, `Stop` and a `Tick` event. Detaching the owner stops it; reattaching does not restart it. A `Tick` handler never runs twice at once: ticks that fall due while one is pending are skipped, not queued, so a slow handler causes no burst afterwards.
- `Window.Show()` shows a window and returns a `Result` carrying a `PlatformException` when the system refuses to create it. `Run` returns that failure for the main window. `ShowDialogAsync` completes with a `Result` of the dialog's outcome or that failure. `Popup.Open` returns pre-issue refusal as a failed `Result`. After issue, compositor refusal or dismissal arrives through the ordinary close path (section 19). `Window.CloseAsync()` raises cancellable `Closing` and completes with whether the window closed. The system's close button takes the same path.

### The loop

Each pass:

1. Waits for a native event, a dispatcher wake or the next timer deadline.
2. Dispatches every pending native event. Each event is one **UI turn**.
3. Runs the dispatcher posts queued before this step, each as one turn. Posts added during this step wait for the next pass.
4. Fires due timers. Timers are kept in a deadline heap on the UI thread.
5. Runs a frame (section 14) for every window that has pending style, layout or damage and whose display is ready for a new image.

Several changes made in one turn produce one frame. Intermediate states are never painted.

### Platform loops

| Platform | Wait | Wake |
|---|---|---|
| Windows | Message queue wait with timeout | Message posted to a message-only window |
| macOS | `nextEventMatchingMask` with timeout | A default-mode Core Foundation source posts an application-defined event. A common-mode timer dispatches work during window, main-menu and status-item menu tracking. |
| Wayland, X11 | `poll` on the display descriptor | eventfd in the same poll set |

While the user drags a window edge, Windows and macOS run their own internal loop. The platform layer then runs the frame directly from the resize callback, so content keeps up with the resize.

### Native modal operations

There is no `DoEvents` and no nested framework loop. Native modal operations, such as file dialogs, are task-based:

```csharp
var file = await OpenFileDialog.ShowAsync(window);
```

The handler's turn ends at the `await`. The loop shows the native dialog between turns, and events received meanwhile are dispatched as normal turns. When the dialog closes, the task completes and the code after the `await` runs as a new turn. No handler is ever suspended inside a native loop.

`Window.ShowDialogAsync(owner)` works the same way: it disables input to the owner and completes when the dialog closes, on every path. While an owner is blocked by a native or SoloUI dialog, input that arrives for it, pointer, wheel, keyboard, text, drag and close requests, is discarded when it arrives, even if one of the owner's routes is suspended, so nothing the user tried on the blocked window replays after the dialog closes. Resize, scale, activation and appearance changes still apply, so the owner keeps laying out and painting. Events that only end state, pointer leave, drag leave and capture loss, still apply, so hover and drop-target state never stay stuck. When blocking begins, an ongoing drag session over the owner is answered with no effect, and a press in progress ends without activation. Blocking covers the owner's popups too: its grabbing popups close with `OwnerDeactivated` when blocking begins, and input arriving at its remaining popups, such as a non-grabbing panel, is discarded under the same rule.

---

## 6. Events

### Handlers return ValueTask

Every event handler and callback returns `ValueTask`, or `ValueTask<T>` when it produces a value. A handler that finishes without suspending allocates nothing.

```csharp
save.Click += async (s, e) =>
{
    status.Text = "Saving...";
    await SaveAsync(name.Text);
    status.Text = "Saved";
};

box.TextChanged += (s, e) => { counter.Text = box.Text.Length.ToString(); return default; };
```

The SoloUI handler delegate is `UIHandler<TArgs>`, returning `ValueTask`. It does not clash with `System.EventHandler<T>`, and code analysis (CA1711) reserves the `EventHandler` suffix for void-returning delegates.

### Raising

- SoloUI stores handlers in its own lists, not multicast delegates, so every handler's `ValueTask` is observed. A handler that is itself a combined delegate is split into its individual targets when subscribed. Each returned `ValueTask` is consumed exactly once, including one that completed synchronously from a pooled source.
- Handlers run in subscription order. Each is awaited before the next handler runs or the event bubbles to the parent.
- `Handled` and `Cancel` are read after the handler completes. A handler may set them after an `await`.
- Exceptions from handlers raise `Application.UnhandledException`. If no subscriber marks the exception handled, it is rethrown out of `Application.Run`. Nothing is `async void`.
- An exception, thrown synchronously or after an `await`, ends that raise: later handlers do not run, a routed event stops bubbling and its default actions, such as focusing or moving focus on Tab, do not run. A behaviour waiting on the raise, such as Busy for a `Click`, ends as if the handler had completed.
- Losing the display connection or essential resource readiness is an expected Run Result failure preserving its typed cause. A wider Result error base does not turn programming exceptions into expected refusals.
- Other work keeps flowing while a handler is suspended: frames, dispatcher posts, timers, other windows and semantic event handlers. The window still repaints during `await SaveAsync()`. Only further input to the same window waits, and only behind a suspended routed input handler (section 7).

### Synchronous callbacks

Work done inside a frame cannot suspend, because the frame and its canvas exist only while it runs:

- Primitive preparation, measure, arrange, painting and hit testing are synchronous. A borrowed Canvas/source-range/frame context never crosses an await.
- A handler of the `PaintBox` control's `Paint` event uses `UIPaintHandler` and borrows `in PaintContext` for the call. It must complete without suspending. If its `ValueTask` is not complete when it returns, the framework raises `InvalidOperationException` through `Application.UnhandledException`, and the canvas it received is no longer usable.
- Item-view data source reads (section 20) are synchronous, because they run while a frame lays out and paints visible items.
- An event raised by a property setter starts its handlers immediately. The setter does not wait: if a handler suspends, the remaining handlers run after it completes, and the framework observes the result. Where failures go depends on whether an event boundary exists:
  - While `Application.Run` is running, every failure, synchronous or asynchronous, goes to `Application.UnhandledException`, and a setter never throws a handler's exception.
  - When an `Application` exists but is not running yet, as while a window is built before `Run`, a synchronous failure propagates to the setter's caller, and a handler still pending is kept by that `Application` and observed once `Run` starts. Creating the `Application` binds it to the creating thread. Its `SynchronizationContext` is installed around each such handler invocation and the previous context restored afterwards, so code after an `await` in the handler is queued to the application and resumes on the UI thread when `Run` starts, while other code on that thread before `Run` keeps its own context and cannot deadlock on the not yet running dispatcher. `Run` must be called on that same thread, or it throws `InvalidOperationException`.
  - When no `Application` exists, a synchronous failure propagates to the caller, and a handler that does not complete synchronously throws `InvalidOperationException` to the caller, because nothing could ever observe it. Suspending without an `Application` is invalid usage. The work has already started and throwing does not cancel it; its `ValueTask` is still consumed exactly once, converted to a `Task`, so the consumption guarantee holds for every raise, and a later failure of that task is left to .NET's unobserved-task mechanism, the one stated exception to framework observation. Tests use the headless platform's `Application`.
  - After `Run` has ended, the `Application` can never run again, so it behaves like no `Application`. Handlers still pending when `Run` ends are not waited for: the dispatcher stops, continuations queued to its `SynchronizationContext` never run, and their outcome is not observed. Application code that left that context, for example with `ConfigureAwait(false)`, may still run on other threads and fail there; that is the application's own code, outside the framework, and such failures reach .NET's unobserved-task mechanism. Work that must finish before the application exits belongs in an async `Closing` handler, which completes before its window closes and therefore before `Run` ends.

### Event arguments

Each window keeps a small pool of argument objects per event kind. An argument object stays valid until its handler completes, including across `await`. A handler that completes without suspending returns its object at once, so the common case allocates nothing.

### Semantic events

Controls report state changes with specific events: Click, TextChanged, CheckedChanged, ValueChanged and SelectionChanged. Notifications describe current committed state, not an immutable historical edit; value notifications coalesce while pending. There is no INotifyPropertyChanged core.

Public UIEvent stores split combined delegates and invoke every target in order. InvokeAsync returns delivery to its one caller; Raise transfers observation once to the setter policy. ValueChangeEvent adds current-state coalescing. Both register with nonvirtual owner cleanup. A source-backed ValueTask is never independently handed to two consumers. A pending argument lease lasts until delivery ends; retirement prevents starting later callbacks without pretending already started application work was cancelled.

Expected operational refusal/cancellation is returned as Result. Built-in Copy/Cut/Paste/Undo return Result<bool, Exception>: true performed, false declined, OperationCanceledException cancelled. Copy performed means the clipboard ownership offer was accepted, not that a remote reader finished. Built-in failures show the standard error popup unless Application supplies its own ActionFailed handler; the actual handler task is observed. Cancellation/decline does not show an error. Presentation failure uses the existing unhandled boundary with the original failure retained, never recursive error popups.

### Cancellable events

`Window.Closing` is cancellable and may ask the user before deciding:

```csharp
window.Closing += async (s, e) => { e.Cancel = !await ConfirmDiscardAsync(); };
```

---

## 7. Input Routing

The platform layer translates native input into SoloUI events in logical coordinates and delivers them to the owning `Window`:

pointer, touch, wheel, key, text input, IME composition, drag and drop, resize, scale change, close request, activation, frame readiness, system appearance change.

### Pointer

- The **target** is the control holding pointer capture. Otherwise it is the deepest visible control under the point that accepts hits, searched topmost first and respecting clips.
- A **disabled** control absorbs the event without receiving it. Clicking a disabled button never activates the card behind it.
- The **route** from target to window is computed once, before delivery. Controls detached by a handler during routing are skipped and lose capture.
- **Delivery order** for each control on the route: the protected `OnPointerDown` override, then the public `PointerDown` event, then the parent. Routing stops when `Handled` is set.
- **Pointer down** captures the pointer to the target until release, then focuses the nearest focusable control on the route. Display-text controls, such as a `Label` without its own `Press`, are skipped by this default: they take focus from the pointer only when a text selection starts (section 17), whatever their `TabStop` says. `TabStop` only decides Tab navigation.
- Drag gestures are arbitrated by the router, not by each control. During a press route, behaviours that could start a drag gesture (text selection, reordering, drag and drop) register as candidates. When the pointer crosses the drag threshold, one candidate claims the press: a drag of an ancestor item, such as reordering a tab or dragging a playlist tile, beats text selection inside it, as in desktop file managers; otherwise the innermost candidate claims. Claiming moves capture to the claimer, even back down the tree, and the previous capture holder sees capture loss, so an armed activation ends without a click.
- `PointerEventArgs.ClickCount` is 1 for a single press and counts up for successive presses of the same button within the system's double-click time and distance, as in WPF. Movement beyond that distance, capture loss or a different button starts again at 1. Backends report the system's double-click time and distance, with 400 ms and 4 logical units where the system defines none; text controls use 2 for a word and 3 or more for a line.
- **Enter and leave** are computed by comparing the old and new hover paths. Leave goes innermost first, enter outermost first. Neither bubbles.
- **Wheel** goes to the control under the pointer and bubbles to the nearest scrollable ancestor. A scroller at its limit passes the remainder to the next scrollable ancestor. Wheel notches arrive from the backend as lines, already multiplied by the system's lines-per-notch setting where the system has one and by 3 otherwise. A scroller converts lines to logical units with the theme's row height. When the native input supplies scroll distance directly, the backend delivers it in logical units. `WheelEventArgs` reports the amount still remaining as it bubbles, and the event is handled once nothing remains.
- Routed pointer moves and wheel events expose the originating device through the read-only `DeviceKind` property on `PointerEventArgs` and `WheelEventArgs`. `SoloUI.Input.PointerDeviceKind` has `Unknown` (the default), `Mouse` and `Trackpad`. The backend uses the native source for each event. On macOS a scroll with a gesture or momentum phase reports `Trackpad`, including one from the touch surface of a mouse, and any other scroll reports `Unknown`. Ambiguous, unavailable and synthetic sources without device provenance report `Unknown`. Pointer down, up, enter and leave report `Unknown` under this contract. Wheel bubbling retains the same `DeviceKind` while the remaining delta changes. Device kind is independent of delta units and resolution. Event routing and wheel consumption retain their ordinary behavior for every kind.
- `WheelEventArgs.Unit` distinguishes lines, logical pixels and pages. `IsPrecise` is true for logical pixels. A Windows vertical wheel page preference routes signed page increments, including fractional detents. Each receiving viewport interprets a page through its own page-scroll action, consumes only the fraction it can move, and leaves any remainder in pages with the original direction. A standalone scrollbar uses its page step. Vertical page requests keep their axis. A recipient without a page action leaves the request for its ancestors.
- Wayland can continue a positively identified finger sequence after the corresponding axis stop using recent motion consumed by the live scroll route. The Wayland provider doubles classified finger pixel displacement before routing. Finger source describes contact with a touch surface and may still have `Unknown` device provenance. Use logical deltas, preserve nested scroll consumption, and distinguish inertial delivery from direct wheel input. A continuation grants no native gesture authority. Cancel it on hold begin for the focused surface when available, before routing new axis input, or when input is interrupted by a key, press, pointer exit, modality, designer interception or the originating route's retirement. Hold detection timing is compositor-dependent. End at the available scroll boundary. Sustained movement carries farther when the receiving scroll owner consumes more same-direction travel in the same gesture. Each axis tracks its own owner and travel. Reversal, a stale gap, owner changes and a fresh gesture reset the buildup. Short adjustments retain their baseline decay, and sustained adjustments slow early decay within a bound while preserving release speed. Other Wayland axis sources stay on direct delivery. Providers that supply native momentum apply it once.

### Touch

Each direct contact is routed independently. Its identity lasts from the initial contact through release or cancellation in the
same showing. Touch leaves cursor hover, mouse capture, and mouse click counts to the pointer route. Trackpad scrolling also
keeps its own wheel route. A platform-recognized magnification gesture identifies a zoom owner and carries scale without
contact identities.

A control can override `SupportedTouchGestures` and `OnTouchGesture` to receive immutable `TouchGesture` values. Positions are
in the showing's logical coordinates. An ordinary `Press` activates on a completed tap. Movement can transfer a pending
tap or hold to an eligible pan owner. Scrollable controls pass any unconsumed displacement to the next eligible ancestor.
Two contacts with a common pinch owner settle their earlier gestures before pinch starts. Disjoint controls can drag
simultaneously. Capture loss, deactivation, and a control leaving the active route cancel the affected gestures.

A finger held still for half a second on a control with a `DragBehavior` lifts it: the contact stops being a touch gesture
and becomes the left button of a pointer, pressed where the finger rests, so the drag source written for the mouse starts,
tracks and drops the same drag. Movement beyond the touch slop before that time pans as usual and never presses. A second
finger cancels the lifted press, and a drag the system has already taken over. Lifting the finger without moving is a
press and a release. Where a held finger could also open a context menu, the inner control wins; on one control the drag
wins. In the browser the in-page drag follows the lifted finger across SoloUI surfaces; on the desktop backends the lifted
press drives pointer drags, and a system drag-and-drop session from a finger is not started.

After a completed, sustained single-contact pan in a supported scroll viewport, recent consumed movement can continue through
that viewport and its scrollable ancestors. The continuation scrolls without raising gesture or wheel events. Short pans
retain their direct movement. A canceled contact, pinch, or manipulation of a control does not start scroll momentum. Fresh
input, loss of the view or the scroll boundary ends the continuation.

### Keyboard

- A key event carries two identities. `Key` is the logical key after the system's keyboard layout, lock state and remapping, for every key, not only letters: a CapsLock remapped to Escape arrives as Escape, and keypad 7 arrives as Home with NumLock off and as keypad 7 with NumLock on. `PhysicalKey` is the key's position on the keyboard, independent of layout and remapping, for position-based shortcuts such as games. Typed characters arrive separately as text input.
- Printable keys identify the key, not the produced character, so shortcuts work on every layout:
  - Shift and other levels never change `Key`: Shift+7 on a US layout is `Key.Digit7` with Shift, not an ampersand.
  - Letters come from the active layout, so Ctrl+Z follows the letter printed for the user.
  - The main-row digit keys are digits by position, as Windows virtual keys treat them, so Ctrl+1 works on French AZERTY, where that key types an ampersand.
  - Other punctuation comes from the active layout's unshifted symbol when `Key` has a member for it, otherwise from the physical position.
- Keys go to the focused control, then bubble through its parents, then reach the window's shortcut table. A TextBox keeps Ctrl+C and Ctrl+A; Ctrl+S, which it does not handle, reaches the window.
- `Window.Shortcuts` is the window's shortcut table: `Add(shortcut, handler)`, `Remove` and `Contains`, where a `Shortcut` is a key and modifiers and adding a duplicate throws `ArgumentException`. An unhandled, non-repeat key down with exactly those modifiers raises the handler as a semantic event, which does not hold the route and never runs twice at once: pressing the shortcut again while its handler is pending does nothing.
- `KeyModifiers.Primary` in a shortcut means Ctrl on Windows and Linux and Command on macOS, so `new Shortcut(Key.S, KeyModifiers.Primary)` is the portable Save. A shortcut's display text, as shown in menus, follows the platform convention, such as Ctrl+S or ⌘S, using `SoloUI.Strings` for modifier names and for key names through `Strings.GetKeyName` and `Strings.SetKeyName`, whose defaults follow the platform convention.
- An unhandled Tab or Shift+Tab moves focus (section 9).
- **Text input** and **IME composition** go only to the focused text control and do not bubble. The platform's input-method connection reads that control's caret rectangle, so the candidate window appears at the caret.

Default actions, such as focusing on pointer down and moving focus on Tab, run after the whole route completes.

A `Window` can override `BeforeButtonInput` to observe a routed key or pointer-button action, including one handled by
a child. The override runs before routing. Its optional returned callback runs after successful routing and default
actions; the borrowed event arguments do not outlive the override call. A failed or retired route discards the callback.

A `Window` can override `OnToolTipInput` to present hover content inside its client area instead of opening the
standard delayed popup. It receives the current topmost hovered control and logical pointer position, or a null hit
when content should be dismissed; the pressed button is `None` except on pointer down. Wheel input preserves the current
hit under a stationary pointer. Returning true handles presentation and suppresses the standard popup; false uses normal
tooltip behavior.

### Ordering

Input to a surface, a window or a popup, is strictly ordered:

- A routed input event, including every handler, bubbling and its default actions, completes before the next input event for that surface is delivered. Routes never cross surfaces: bubbling ends at the surface root, and keys a popup leaves unhandled go to its owner window's shortcut table. A completed route therefore never applies capture, focus or activation after newer input.
- While a route is suspended, later input for that surface waits in arrival order, and other surfaces are unaffected. A popup opened by an awaiting owner route still receives its input. Combine only consecutive pointer moves with the same `DeviceKind`. A change of kind starts a new move event. The latest position is `WindowPosition`. `PointerEventArgs.IntermediateWindowPositions` holds earlier points of that same kind, oldest first, in surface-root coordinates. The span is empty unless moves were combined and stays valid for the whole route, including after an `await`. A span itself cannot cross an `await`. Retain at most 256 intermediate points per combined event, dropping the oldest first.
- Capture loss, deactivation and close requests are ordered with input. Configuration, resize, scale and system appearance changes, is not: it applies at once even while a route is suspended, so a window whose handler awaits a dialog keeps laying out and painting at its new size and scale, and the handler sees the new geometry when it resumes.
- Semantic events raised by a behaviour, such as `Click` on pointer release, do not hold the route. Their handlers start when raised; a pending activation handler leaves the control Busy (section 8) while input continues.
- A routed input handler that awaits long work therefore delays the window's input. It should start the work and set `Handled` instead.

### Cursor

- Every control has `Cursor`, of type `Cursor?`. `null`, the default, inherits the parent's effective cursor; the window's root default is the arrow.
- `Cursor` values are the named system cursors (arrow, I-beam, hand, progress, wait, crosshair, move, not-allowed, grab, grabbing, and horizontal, vertical and diagonal resize) or a custom cursor.
- A custom cursor is `Cursor.FromBitmap(image, size, hotSpot)`. `size` is the cursor's extent and `hotSpot` its active point, both in logical units, like all other geometry. The cursor copies the image into its own immutable snapshot, so disposing or changing the `Bitmap` afterwards never affects it. Backends render the snapshot at the window scale, scaling extent and hot spot together and rounding the hot spot to whole physical pixels; on Wayland the hot spot is passed in surface-local units.
- A control whose parts need different cursors, such as a splitter bar, a column edge in a table header or the text inside a padded field, overrides the protected, synchronous `CursorAt(PointF localPoint)`. It receives a point in the control's own logical coordinates, inside its bounds, and returns a `Cursor?`; `null` inherits the parent's effective cursor. The default returns `Cursor`.
- The cursor is resolved from the same topmost hit path used for pointer input:
  1. During a drag session, the system's drag cursor.
  2. During pointer capture, the cursor resolved when the capture began is kept until release, wherever the pointer goes, including over other controls and outside the window. `CursorAt` is not asked about points outside the capturing control, so selecting text and dragging past it keeps the I-beam. Setting the capturing control's `Cursor` during the gesture replaces the kept cursor. Capture exists only while a pointer button is held. Each backend provides it with its platform's mechanism, such as the implicit grab on Wayland and X11 or `SetCapture` and `ReleaseCapture` on Windows; SoloUI adds no global pointer grab and no pointer warping.
  3. Otherwise, walking the hit path from the deepest control outward: a control that is effectively disabled, itself or through an ancestor, supplies no cursor and also hides the controls it covers, so the nearest enabled ancestor decides. The first enabled control on the path that is Busy, or inside a Busy control, shows the progress cursor. Otherwise the deepest enabled control's `CursorAt` result decides, with `null` passing to the next control outward.
- The cursor is resolved again when the pointer moves, when capture starts or ends, and, without pointer movement, after layout, scrolling, tree and z-order changes, and changes to a relevant `Cursor`, Busy or Disabled state.
- Built-in text controls prefer their local `Cursor` declaration to their own I-beam. Selectable captions use the I-beam over participating text. Text-entry controls use it across the padded entry body, including read-only bodies that admit selection. Non-editable ComboBox bodies and live field command hits, such as clear and spinner buttons, use ordinary cursor inheritance. A child cursor still takes precedence on its hit path, and a decorative field glyph remains part of the entry region.
- Splitters and column edges use the matching resize cursor, and actionable scrollbar areas use the hand unless the caller supplies a cursor. An admitted left-button thumb drag temporarily shows the grabbing cursor with the platform's fallback where needed. Left release ends tracking and restores the ordinary capture cursor before release handlers, even when another button keeps capture. Final release or loss restores the live hit cursor.

### Drag and drop

- A control accepts drops when `AllowDrop` is true; drag events skip controls without it and, like the cursor, disabled controls and what they cover. The arguments carry the data, the position, the modifiers, the allowed effects and a settable `Effect` that is coerced to `None` outside the allowed set.
- `DragEventArgs.SuggestedEffect` is a read-only hint carried from the platform's `DragInput` on Enter and Over: its latest provisional negotiated action, one allowed effect, or `None` when no suggestion is available. Native action changes produce another Over even without pointer movement. This action reflects source, target and system negotiation; it does not reveal which modifier keys are held, and backends never synthesize modifiers from it. Modifiers remain the latest state actually reported by the system. `Effect` still starts at `None`: `AllowDrop` and a suggestion alone do not accept a drop. A handler or component accepting the data may choose the suggested effect, or its own allowed effect, including explicitly refusing with `None`; its choice is attributed to that live target as before. There is no new framework-wide modifier fallback or automatic acceptance. Drop carries the final negotiated `DroppedEffect`, fixed for that delivery; a hint never overrides it or guarantees that an earlier request succeeded.
- It receives `DragEnter`, `DragOver`, `DragLeave` and `DragDrop`, routed like pointer events: each event's recipient and ancestor route are fixed before delivery. Controls detached or made ineligible during the route are skipped, but a drop is never retargeted, so a handler that moves another control under the pointer cannot make that control receive the same drop. Moving between targets sends `DragLeave` to the old target before `DragEnter` to the new one. The argument carries the data, the pointer position and the allowed effects, and the handler sets the chosen effect (copy, move, link or none).
- A control starts a drag from a pointer handler with `DoDragDropAsync(e, data, allowedEffects)`, returning `ValueTask<Result<DragEffects, PlatformException>>`. The supplied `PointerEventArgs` must belong to the control's current pointer-down or pointer-move delivery on its surface, with a live captured press and a button held. Using arguments outside that route contract or starting a second concurrent drag throws `InvalidOperationException`. An old delivery cannot borrow a newer press, including after a close and reopen.
- With a valid routed call, an unsupported or expired native press origin or another refusal to start returns a failed `Result` carrying `PlatformException`. The same applies if the surface is lost during handoff after route validation. Once a session starts, its success value is the final negotiated effect. A session cancelled or ended without an accepted drop completes successfully with `DragEffects.None`. Drag is a native modal operation (section 5):
  - Handoff completes the routed input event at once. The event counts as handled, bubbling stops, and pointer capture is released. A native start refusal after handoff leaves that route ended.
  - The drag session runs between turns and delivers its own `DragEnter`, `DragOver`, `DragLeave` and `DragDrop` events, including to the source window. They never wait behind the route that started the drag.
  - When the session ends, the task completes and the code after the `await` runs as a new turn. Awaiting it inside a routed handler is therefore safe.
- On Wayland, a negotiated Move returns successful `DragEffects.None` and retains the original data. Compositor completion and a successful payload write can also occur after the destination refuses delivery. A `Copy` result is reserved for a negotiated copy.
- The shared drag behaviour starts a drag once the pointer moves past the system drag threshold while pressed.
- Data is text or a list of files. Files dragged in from the system file manager arrive as file paths.
- Reordering inside one control, such as tabs, table columns and tree items, uses the shared drag behaviour as a captured gesture inside that control, with no system drag session: it starts once the pointer passes the system drag threshold, follows the pointer, and Escape or capture loss cancels it and restores the order. A system session is started only for data that leaves the control. Backends report the system drag threshold beside the double-click distance.
- Dragging data out of the application to other programs comes later.
- The platform layer connects to the system mechanism: the Wayland data-device protocol, OLE drag and drop on Windows, and the dragging protocols on macOS.

### Window events

| Event | Effect |
|---|---|
| Resize | Layout invalidated |
| Scale change | Style and measure invalidated for the whole tree |
| Close request | `Closing` raised; the window closes unless cancelled |
| Activation or deactivation | Update `Window.IsActive`, settle keyboard focus and popup routing, then raise `Window.ActivationChanged` |
| System appearance change | The Default theme is resolved again |

---

## 8. Interaction States

The framework owns each control's interaction state. Custom controls get it without writing code.

States are combinable flags: `Hovered`, `Pressed`, `Focused`, `Busy`, `Disabled`. The visible state is chosen in this order: Disabled, Busy, Pressed while hovered, Hovered, Default. The focus ring is drawn independently on top.

Theme state colours (section 11) read the flags. State changes apply immediately. A hover-only change can limit repaint within the control's clipped area when the framework can prove painting is independent of that change. Intersecting custom paint and any other paint whose independence is unknown still repaint.

### Activation

1. The pointer enters: **Hovered**.
2. Pointer down inside: **Pressed**, and the control captures the pointer.
3. Dragging out while pressed shows the normal look but keeps capture; dragging back shows Pressed again.
4. Release inside: Pressed clears and the control **activates** (for example, raises `Click`).
5. If the activation handler has not completed, the control is **Busy**. Further pointer and keyboard activations are dropped, not queued, and the busy cursor shows over the control. Other controls are unaffected.
6. When the handler completes or throws, Busy clears and hover is recomputed from the current pointer position.

Release outside the control, capture loss, window deactivation, focus loss during a keyboard press, or the control being disabled, hidden or detached while pressed ends the press without activating.

With busy-blocking turned off, several activations can be pending at once; the control stays Busy until all of them have completed, so one completion never clears another pending activation.

Keyboard: Space press shows Pressed and Space release activates. Enter activates immediately.

A per-control property turns busy-blocking off, for a button that becomes "Stop" while its work runs. Blocking is the default.

Changes made from code always apply. Only user activation is gated.

### Value-entry controls

By default, controls where the user types or drags a value (text boxes, sliders, list selection) keep accepting input while a change handler is pending. The handler is never run twice at once. When it completes, it runs once more with the latest value if the value changed meanwhile. A component may define a better behaviour.

---

## 9. Focus

- The window has one focused control. Focus moves with the pointer (section 7), with Tab and Shift+Tab, and from code.
- `TabStop` decides whether Tab reaches a focusable control; it defaults to `true` for interactive controls and `false` for display text, which can still take focus by selecting text in it.
- Tab order follows tree order unless the application sets `TabIndex`, a `int?` scoped to the parent as in WinForms: within one parent, children with a `TabIndex` come first in ascending order, ties in tree order, then the rest in tree order, so a container's subtree stays together. Shift+Tab walks the same order backwards.
- Hidden, disabled and detached controls cannot hold focus. When the focused control becomes one of these, focus moves to the next eligible control.
- A window remembers its focused control across deactivation.
- IsFocused reports retained content focus. HasKeyboardFocus additionally requires actual keyboard receipt on the active surface. A transient menu navigator takes app-local keyboard delivery without moving content focus or clearing selection. Precedence is innermost grabbing popup, then transient navigator, then retained focused control. This is not an OS keyboard grab.
- Keyboard transfer cancels an armed Space press and suspends the editor's IME context; return enables a fresh native input revision. Escape/dismissal, leaving navigation, detach or deactivation retires the session. Tab ends navigation and uses ordinary focus traversal. Menu/toolbar pointer activation does not steal content focus.
- A cross-control text range retains focus at the control where selection started; extending it does not focus each crossed control. Genuine content-focus movement clears that active range; deactivation/navigation/context-menu capture only changes its active appearance.
- A dialog or popup restores the focus it took when it closes.
- Controls never implement their own focus system.

---

## 10. Properties and Invalidation

A property setter compares, stores and declares what the change affects:

| Affects | Effect |
|---|---|
| Paint | The control's painted area is added to the window damage |
| Measure | The control and its ancestors are marked for layout, up to the first ancestor whose size does not depend on its children |
| Inherited | The control's subtree is marked for style resolution |

One protected helper guards owner thread/terminal state before mutation and applies invalidation. Direct mutation of a composed source also guards the receiving control first. Source commits transform dependent view state and invalidate all consumers before the mapped coalesced change event; the setter does not also raise it.

Typed properties retain ordinary setters. Their metadata separately supplies the actual declared request and its presence through TryGetDeclaredValue, plus reset and code writer. Effective values or native confirmations are never substituted for the request. An explicit value equal to today's default remains explicit; ResetFont/ResetPadding and corresponding resets remove that request. Window.State can therefore retain requested Maximized while its getter still confirms Normal. Runtime confirmations do not overwrite saved designer initialization declarations.

An application never calls a refresh method after setting a property. Invalidation during painting schedules another frame; it never re-enters painting.

### Colours and ambient values

- An unset colour property holds `Color.Empty`. `Color.Empty` is not equal to `Black`, `Transparent` or any ARGB value. `ToArgb()` maps it to 0, so code that saves colours must also store `IsEmpty`.
- Effective `ForeColor` resolves in this order:
  1. the value set on the control itself;
  2. the theme role the control type uses, through the protected virtual `DefaultForeColor(Theme)`, such as `PrimaryForeground` on a Primary `Button`; the default returns `Color.Empty`, meaning no role;
  3. for a control type with no role, such as `Label`, the parent's effective value, which carries a value set explicitly on an ancestor;
  4. at the window, the theme's `Foreground`.

  A role therefore beats an ancestor's explicit colour: a Primary button inside a red-texted panel keeps its readable `PrimaryForeground`, while labels in that panel turn red.
- Effective `BackColor` never inherits, except through the backdrop role of `ScrollView` (section 14): it is the value set on the control, otherwise the role from the protected virtual `DefaultBackColor(Theme)`, such as `Primary` on a Primary `Button` or `Background` on a `Window`, otherwise `Color.Empty`, which leaves the control transparent so whatever lies beneath shows through.
- `Font` uses one shared resolution for its getter, measurement and painting and always returns a font, including before attachment. The nearest explicitly set `Font`, walking from the control through its ancestors, wins. If none is set, the nearest non-null type default from protected virtual `DefaultFont(Theme)` wins, otherwise the effective theme's `Font`. The base hook returns null to mean no type role; small-text components use `Theme.SmallFont` through this hook. A type default never overrides an ancestor's explicit font request. Assigning null clears the explicit request and resumes resolution; the getter is non-nullable, with a nullable setter contract.
- Other unset colours resolve from the theme role the control type uses. For example, a Button's background is `Primary`.
- A control type with no background role, such as `Label`, is transparent while `BackColor` is unset.
- `Panel.UseThemeBackground` defaults to `false`. When enabled, an unset `BackColor` resolves to the effective theme's `Background` and follows that theme as it changes. An explicit `BackColor`, including `Color.Transparent`, takes precedence. Setting `BackColor` to `Color.Empty` restores the enabled role. Scroll-copy eligibility still follows the paint, opacity and overlap rules in section 14.
- Background composition uses the resolved BackColor/state role and shape before content. There is no separate Control.OnPaintBackground/OnPaint override pipeline. Explicit custom painting participates in the same composition and declares conservative paint/motion semantics (section 14).
- A value set on the control always wins.
- `Font`, `ForeColor` and `BackColor` are declared once on `Control`; their getters return the effective value.
- Every control exposes one non-null `EffectiveTheme`, shared by layout, measurement, painting and its effective property getters. A control belonging to a window uses that window's theme resolution even before the native surface is shown. Without a window it uses the framework default, resolved from available application appearance or White when no appearance is available. Resolution is lazy and follows attachment, theme and appearance changes; constructors do not capture defaults. Effective foreground and font are usable before attachment. Components do not repeat `Window?.EffectiveTheme ?? Theme.White`, read the unresolved theme for metrics, or supply a second fallback during painting. An absent native surface remains an explicit lifecycle condition, not a reason to invent successful measurement or rendering.

---

## 11. Theme

Each `Window` has a `Theme`. Popups and dialogs use their owner window's theme.

A theme contains named colour roles following the shadcn/ui set:

| Role | Use |
|---|---|
| `Background`, `Foreground` | Window and default text |
| `Card`, `CardForeground` | Grouped surfaces |
| `Popover`, `PopoverForeground` | Menus, dropdowns, tooltips |
| `Primary`, `PrimaryForeground` | Main actions |
| `Secondary`, `SecondaryForeground` | Secondary actions |
| `Muted`, `MutedForeground` | Subdued surfaces and text |
| `Accent`, `AccentForeground` | Highlights; follows the system accent colour in Default |
| `Destructive`, `DestructiveForeground` | Dangerous actions and errors |
| `Warning`, `WarningForeground` | Warnings, such as the warning icon of a message dialog |
| `Border` | Borders and separators |
| `Input` | Input field borders |
| `Ring` | Focus ring |
| `Selection` | Selected items and rows |
| `SelectedTextBackground` | Fill behind selected text |
| `SelectedTextForeground` | Optional selected glyph ink |

It also contains a default font family and size, a monospace font family, a corner radius, a border width, a base spacing unit, the `ThemeMetrics` sizes, gaps and paddings below, which controls read instead of fixed numbers, and the popover and dialog shadows as `RectangleShadow` values (offset, blur radius and colour; `RectangleShadow.None` for no shadow).

The shared default appearance is flat and square, in the style of the VS Code interface: corner radius 0, 1-pixel borders, a 1-pixel `Ring` outline for focus, no shadows except under popups, and compact spacing. The AppKit default uses distinct window and field surfaces, 6-unit corners, 28-unit controls and a 3-unit rounded outer focus ring. It follows macOS appearance and accent. Explicit themes keep their own appearance.

### Default metrics

| Item | Value |
|---|---|
| UI font | Inter 13 px on an 18 px line; 12 px for secondary text, tooltips, status and error messages; 14 px semibold for dialog titles; 11 px uppercase semibold in `MutedForeground` for section headers |
| Monospace font | JetBrains Mono 13 px on a 20 px line, for code and data editors |
| Numbers | Tabular figures in tables and number fields |
| Spacing unit | 4 px |
| Control height | 26 px |
| Rows | 22 px in lists, trees and tables; 24 px menu items |
| Bars | Title bar 30 px, menu bar 28 px, toolbar 34 px, tabs 35 px, status bar 22 px |
| Corner radius | 0; radio buttons are the only round shape |
| Border | 1 px |
| Focus | Shown while the control has keyboard focus, however focus arrived: a 1 px `Ring` outline 2 px outside the control; text fields and dropdown fields turn their own border `Ring` instead, and the focused row of a list, tree or table gets a 1 px `Ring` outline inside it |
| Popover shadow | 0 4 px 12 px at 25 % black; dialogs 0 8 px 24 px |
| Scroll bar | 12 logical units, no arrow buttons. The thumb fills the arranged cross span with an inner divider and a one-unit exterior gap. |
| Icons | `IconSize` 16 px in buttons, bars and the menu icon column, and the check box and radio box size; `SmallIconSize` 14 px inside fields, rows and tabs |
| Gaps | `IconGap` 6 px between an icon and its text; `ItemGap` 8 px between dialog buttons, between a check box, radio or toggle and its label, and between tiles |
| Padding | `ButtonPadding` 12 px left and right of buttons, tabs, the status bar and menu item ends; `FieldPadding` 8 px left and right of fields, list rows, table cells, dropdown items and the toolbar; `ContentPadding` 16 px in dialogs; `PopupPadding` 4 px above and below menu and dropdown items |
| Indent | `Indent` 16 px per tree level |

State colours mix the base role toward `Foreground` (hover 12 %, pressed 22 %) or toward `Background` (busy 35 %, disabled 60 %, with disabled text 55 %). A selection whose control does not have keyboard focus mixes `Selection` 25 % toward `Background`. The active tab has a 1 px `Primary` line on top. A hovered menu item and the chosen item of an open list are filled with `Primary`.

Text and item selection fills are independent. Inactive selection applies `InactiveSelectionAmount` to its respective fill. A null `SelectedTextForeground` preserves ordinary per-run glyph colors. Explicit nonnull ink applies within the active selection range even if the fill is transparent. It also applies within a visible inactive highlight. The selected ink retains its alpha. A fully faded inactive highlight preserves ordinary ink. Inherited shipped ink keeps the readable-ink fallback for adverse opaque inactive mixes and preserves ordinary ink with translucent fills. Changing either fill leaves the selected ink declaration intact.

Tab headers omit the exterior focus outline with the shipped ring colour and geometry. Keyboard focus, navigation, and the active tab line still apply. Explicitly assigning `Ring`, `FocusRingWidth`, or `FocusRingOffset` enables the shared outline on focused headers, including an assignment of the shipped value. Unrelated theme and metric edits preserve the default. Theme and metric record equality reflects this focus styling distinction.

An ordinary Primary button with its default colour roles mixes hover and press toward Background when both ordinary state blends reduce caption contrast and both Background blends improve it. Explicit button colours use the ordinary theme state mixes. The Primary role remains available for menu highlights, progress fills and checked controls.

In the shipped Light appearance, including system Light, Primary and Destructive buttons with their default colour roles mix their Busy background 15 % toward `Background`. The caption keeps its role colour. Dark, fixed custom themes, explicit button colours and other roles use the theme's `BusyAmount`.

### Shipped palettes

| Role | White | Black |
|---|---|---|
| `Background` | `#FFFFFF` | `#1F1F1F` |
| `Foreground` | `#3B3B3B` | `#CCCCCC` |
| `Card` / `CardForeground` | `#F8F8F8` / `#3B3B3B` | `#181818` / `#CCCCCC` |
| `Popover` / `PopoverForeground` | `#FFFFFF` / `#3B3B3B` | `#222222` / `#CCCCCC` |
| `Primary` / `PrimaryForeground` | `#005FB8` / `#FFFFFF` | `#0078D4` / `#FFFFFF` |
| `Secondary` / `SecondaryForeground` | `#E5E5E5` / `#3B3B3B` | `#313131` / `#CCCCCC` |
| `Muted` / `MutedForeground` | `#F3F3F3` / `#616161` | `#2A2A2A` / `#9D9D9D` |
| `Accent` / `AccentForeground` | `#005FB8` / `#FFFFFF` | `#0078D4` / `#FFFFFF` |
| `Destructive` / `DestructiveForeground` | `#C42B1C` / `#FFFFFF` | `#C42B1C` / `#FFFFFF` |
| `Warning` / `WarningForeground` | `#BF8803` / `#1F1F1F` | `#CCA700` / `#1F1F1F` |
| `Border` | `#E5E5E5` | `#2B2B2B` |
| `Input` | `#A0A0A0` | `#505050` |
| `Ring` | `#005FB8` | `#0078D4` |
| `Selection` | `#BBD8F3` | `#0C4064` |
| `SelectedTextBackground` | `#379DD2` | `#3DAEE9` |
| `SelectedTextForeground` | `#101820` | `#101820` |

Under the Default theme, `Accent` follows the system accent colour.

- Hover, pressed, busy and disabled colours are derived from the base role by the theme. Controls never hard-code state colours.
- SoloUI ships three themes: **White**, **Black**, and **Default**, which picks White or Black from the system light/dark preference and follows it when it changes.
- Replacing a window's theme, or a system appearance change, marks the whole tree for style resolution at the start of the next frame. Every control picks up the change, custom controls included.
- The bundled default font is Inter. Noto Sans Symbols 2 supplies text symbols before the monochrome Noto Emoji fallback.
  System fonts supply other missing scripts and symbols.

Appearance: one SoloUI look on every desktop. The system title bar is used where the platform provides one. SoloUI draws a themed title bar, with window buttons and resize edges, where the platform requires it, such as GNOME on Wayland.

Set `Window.PreferClientDecorations` in the initializer to request the SoloUI title bar. Win32 removes the caption while retaining the native resize frame. Wayland requests client decoration and uses the compositor's confirmed mode. X11 uses the window manager's decorations when available, and AppKit retains its native title bar. Full-screen windows have no SoloUI title bar.

Set `Window.CaptionContent` in the initializer to add a content band. On supported Win32 windows, the band shares the top row with the native caption buttons and reserved window drag space. When SoloUI draws the Linux title bar, caption content shares that row with the managed caption controls and reserved drag area. With a separate system title bar or in full screen the band stays in the client area.

The Linux client bar honors the available GNOME or KWin button placement read when the backend opens. With KDE Breeze the application draws the combined band using the desktop's configured active and inactive caption palette, Breeze button sizes and shapes, and the application icon for the system menu. The top corners of a floating Breeze caption are rounded when the surface supports alpha. Tiled and maximized Wayland windows have square corners. Other decoration styles use the theme's foreground and state colors. Window controls preserve content input focus. A desktop that retains its own frame continues to draw and operate its decoration. When the X11 manager publishes per-window allowed actions, the caption uses those actions for window-manager commands and gestures. Application Close follows the window's ordinary closing handler. The X11 desktop toggle appears for managed windows that can change desktops across multiple workspaces. It reflects the window manager's reported membership. Pinning uses all desktops and unpinning returns the window to the current desktop. Wayland applies the decoration mode and advertised caption commands with the acknowledged surface configuration and offers the compositor's window menu when supported. Available commands in that menu, including any workspace placement, are compositor policy.

A caption band with a `CaptionBackgroundGradient` continues the brush behind supported hosted Win32 window buttons, including translucent gradients. SoloUI supplies their visible artwork and native hit codes. Accepted presses issue Windows window commands.

---

## 12. Layout

### Sizing

Controls size to their content unless `Size` is set. A Button fits its text plus padding; changing its text or font resizes it.

Every control has:

- `Margin` and `Padding`, with defaults derived from the theme spacing unit;
- `MinimumSize` and `MaximumSize`; when they conflict, the minimum wins, as in WPF;
- `HorizontalAlignment` and `VerticalAlignment`, both of the one axis-neutral `Alignment` enum (`Start`, `Center`, `End`, `Stretch`), used when a container gives the control more space than it needs. The same enum serves `StackPanel`'s cross-axis alignment and text alignment on both axes;
- `Name`, a string identifying the control, empty by default and not required to be unique. `Find<T>(name)` on a container returns the first descendant in tree order with that name and type, or `null`; diagnostics and test failures show the name.

`Control` carries only properties that more than one container or component uses. Placement that only one container understands, such as a grid span, belongs to a wrapper type owned by that container.

`Visible = false` removes the control from layout. There is no separate hidden-but-occupying state.

### Window size and state

- A window without an explicit `Size` takes the desired size of its content, measured within the size bounds the system suggests where it reports them, such as Wayland's configure bounds, and clamped to `MinimumSize` and `MaximumSize`. When the content has no intrinsic size, such as a single docked fill panel, the window is 800 by 600 logical units. The same policy applies on every platform; the system's own default size is never used. The content is measured before the native window exists, with the window's theme, the application's appearance and fonts, and its owner's scale, or 1 without an owner; the scale the system then confirms re-lays it out like any scale change.
- `Window.Zoom` enlarges everything in a window compared with the scale of the system. All lengths of the window, its size limits included, then count in the enlarged pixels. A change keeps the window as large as it is. Its popups take the zoom with which they open;
- Once the system confirms a surface extent, the root measures and arranges within it. Window size limits continue to guide native sizing requests. The system can confirm a smaller or larger extent, for example when tiling a window.
- Window size limits sent to a system that takes whole logical units, such as Wayland, round the minimum up and the maximum down, which keeps every feasible range. When that leaves no whole size between them, the rounded-up minimum is used for both, following the minimum-wins rule, and the window reports the size the system actually confirms. This is documented coercion, not a failure, and applies equally when the window is created and when its limits change later.
- `Window.State` reports only states the system confirms. Where a request cannot be confirmed, such as minimizing on Wayland, whose protocol has no minimized state, the state keeps its last confirmed value; frame scheduling still follows display readiness, so a hidden window draws nothing.
- Window-state requests do not change the reported `Window.State` until confirmed; `StateChanged` and its protected hook run only after confirmation. A request before showing is retained for native creation/showing. A refusal leaves the confirmed value unchanged. The coherent core exposes the explicit request operation alongside the confirmed state.

### Automatic window chrome

Core owns private chrome coordination for each shown Window. From confirmed `SurfaceConfiguration.SystemTitleBar` and state it adds/removes the C1 `TitleBar` and owns resize hit regions: use the system titlebar when supplied, a themed titlebar otherwise, and neither titlebar nor resize handles in fullscreen. Maximized windows keep their titlebar but no interactive resize edges. Titlebar height comes from the theme. It reserves one top band inside the native surface; resize strips/corners overlay the outer surface edges and reserve no Dock space or separate child controls. Confirmed surface size and all routed coordinates remain in that same whole-surface coordinate system.

Chrome parts are internal children, absent from public `Controls` and designer content. Core measures and arranges public content inside the remaining client rectangle, with Window padding applied there; chrome never enters the ordinary Dock/Anchor enumeration. Changes to chrome mode or confirmed state invalidate the required layout and paint even if size and scale stay unchanged. Content-sized measurement includes the titlebar band when present. Private chrome and public content share the existing frame, hit path, scale and lifetime authorities.

TitleBar reads its owning window's title and confirmed state and invokes core action helpers; it does not call backends or place sibling content itself. Interactive move/resize helpers take the live routed pointer event, validate its surface/pressed gesture, retain the originating press authority, and retire the framework gesture as they hand it to the system. Use the shared threshold/click tracking so a click can still become double-click maximize/restore. System-menu requests use a routed pointer/key origin and a point in surface-local logical coordinates. The internal native seam is `ShowSystemMenu(position, origin)`, returning `Result<PlatformException>`: unsupported, stale or foreign authority is an explicit failure, and success means the request was issued, not confirmed visibility. Connection failures retain the normal platform failure path. Alt+Space is routed through window/core because caption controls do not take focus. There is no mandatory emulated menu when the platform lacks this optional operation.

### Measure and arrange

A parent asks a child for its desired size, then assigns its bounds. The public `Measure` and `Arrange` methods are non-virtual and do the bookkeeping; controls override the protected `MeasureCore` and `ArrangeCore` hooks. `Bounds` is relative to the parent; painting uses control-local coordinates starting at (0, 0).

A control with an explicit size stops re-layout from climbing to its ancestors, so typing in a fixed-width TextBox never re-lays out the window.

For controls whose content reflows to a different height, content-sized layout reserves the height required at the fitted width. When the measure offer is narrower than the authored width, Auto height measures the content within that offer while preserving the authored width request. Frames account for their insets, tabs for their strip and selected page, and navigation views for their active page. Authored or allocated heights and scroll viewport limits still apply.

Layout rounding works in logical units, so geometry and pixels never disagree:

- Desired sizes round up to whole physical pixels, so measured content is never cut.
- Arranged edges round to the nearest physical pixel edge, ties toward positive infinity, computed from absolute surface coordinates, relative to the window or popup root being drawn, so two neighbours sharing an edge get the same pixel. `Bounds` and `LocalBounds` report the rounded edges converted back to logical units; at scale 1.25 a control placed at x 0.3 with width 1 reports x 0 and width 1.6, exactly its two physical pixels.
- Every later mapping to pixels, the canvas origin, local drawing and clips, uses the same rule on absolute coordinates, so painting `LocalBounds` fills exactly the control's physical pixels at every origin and scale. Rounding ties toward positive infinity is unchanged by adding a whole-pixel origin, so rounding a local value and then adding the integer origin gives the absolute result for negative coordinates too. Clamping to the integer range does not commute with adding the origin, so the mapping adds the origin first and rounds and clamps the absolute value once.

### Dock and Anchor

Every control has `Dock` and `Anchor`, both of type `Edges` (`None`, `Left`, `Top`, `Right`, `Bottom`, `Fill`). `Anchor` combines edges and defaults to `Edges.Left | Edges.Top`. `Dock` takes one edge or `Edges.Fill`; any other value throws `ArgumentOutOfRangeException`. The Window's default layout and `Panel` honour both; `Dock` wins when both are set.

For property-expressible placement, `Control.Location` is the requested position of the control's own top-left edge in the parent's content area, a finite logical `PointF` defaulting to `(0, 0)`, excluding margin, paired with the requested `Size`. This meaning also applies when Location was never assigned: default zero places the control's own edge at the content origin, not its margin box. There is no hidden assigned/unassigned placement mode, and changing margin does not reinterpret Location. Undocked children in `Panel` and the Window layout use it; Dock takes precedence, and StackPanel/Grid use their own placement. `Bounds` remains the actual rounded layout result. A placement edit establishes the new logical anchor baseline; resizing derives from that baseline. `Panel.Add(control, bounds)` and the live designer use the same property authority. Location never means global screen position; surface roots are not positioned through it.

- Docked children take space in `Controls` order: the first docked child takes the outer edge.
- Anchored children keep their distance from the anchored edges of the parent's content area as the parent resizes:

| Horizontal anchors | On parent resize |
|---|---|
| Left | Keep left gap and width |
| Right | Keep right gap and width |
| Left and Right | Keep both gaps by changing width |
| Neither | Keep width and offset from the horizontal centre |

  Top and Bottom work the same vertically. Placement is recorded in logical coordinates, and each resize is computed from the recorded placement, not from previously rounded results. Sizes never become negative; if size constraints prevent keeping both gaps, the leading edge stays fixed.

`StackPanel`, `Grid` and other layout containers ignore `Dock` and `Anchor` and apply their own rules.

### Containers

| Container | Layout |
|---|---|
| `Panel` | Dock and Anchor; explicit placement with `Add(control, bounds)` |
| `StackPanel` | Children in a row or column, with spacing and a cross-axis alignment for all children, such as centring a column of controls |
| `Grid` | Rows and columns (see below) |
| `ScrollView` | Content measured without limit along the scroll direction; viewport and scroll bars |
| `SplitView` | Two panes, `First` and `Second`, with a draggable splitter; `SplitterPosition` is the first pane's size on whole physical pixels, `FixedPane` chooses which pane keeps its size on resize, and the first pane's minimum wins when both minimums cannot fit |
| `TabView` | Pages selected by tabs: `TabPage` controls with `Text`, an optional `Icon`, `CanClose` and one `Content`. Closing raises the cancellable `TabClosing`, then removes the page and raises `TabClosed`; removal detaches and never disposes the page. Dragging a tab reorders it in the strip and shows it above the client content at the pointer's original grab point. Escape restores its prior order. Overflow scrolls with the selected tab kept in view. Optional `TrailingContent` takes its measured width after reserving room for headers and overflow and receives input as a normal control. The selected page still fills the body |

Containers take placement through their own methods or wrapper types. There are no attached properties.

### Grid

- `Columns` sets the column count. Children flow left to right, then top to bottom, adding rows as needed, so a two-column grid of labels and fields needs no row or column numbers.
- `ColumnWidths` and `RowHeights` are lists of `GridLength`: `Fixed(units)`, `Auto` (fit to content) or `Share(weight)` of the remaining space. Columns without an entry share the remaining space equally; rows without an entry fit their content. More column entries than `Columns` throws `ArgumentException`. A form is typically `ColumnWidths = [GridLength.Auto, GridLength.Share(1)]`.
- `Separators` draws lines: none, between cells, or between and around cells. Lines follow cell boundaries: a separator stops at a spanning cell and never crosses its interior.
- A child that needs more than one cell, or a fixed cell, is wrapped in `GridCell<T>`, which has `ColumnSpan`, `RowSpan`, optional `Row` and `Column`, and `Content` of type `T`. The wrapper takes part in layout only: it paints nothing, takes no focus and passes hit testing to its content. Fixed placement never moves: with both `Row` and `Column` set the cell may overlap others; with only `Row` set it takes the first column in that row where its span fits, and when none fits it goes to column 0 of that row and overlaps, rather than moving to another row; with only `Column` set it takes the first row where its span fits, adding rows as needed. Auto-flowing children skip cells already taken by fixed cells.

### Scrolling

- `ScrollView` holds one `Content` control. `HorizontalScroll` and `VerticalScroll` are `ScrollMode` values (`Disabled`, `Auto`, `Always`), by default `Disabled` horizontally and `Auto` vertically; content is measured without limit only along enabled axes.
- `ScrollOffset` is clamped to the extent and applied rounded to whole physical pixels with the shared rule, so content edges stay on pixels and every scroll moves by whole pixels, which scroll-by-copy (section 14) requires.
- Scroll bars are internal parts that take `ThemeMetrics.ScrollBarSize` when shown, with a corner square when both show. Deciding `Auto` bars measures at most twice and never toggles a bar back within one layout pass, so a bar that removes the need for the other cannot oscillate.
- `ScrollIntoView(control)` scrolls the least distance that shows a descendant.

### Building forms in code

Containers accept their children in object initializers, so a form is written as one expression:

```csharp
ComboBox language;
Button save;

var form = new Grid
{
    Columns = 2,
    Dock = Edges.Fill,
    Separators = GridSeparators.Between,
    Controls =
    [
        new Label { Text = "Language:" },
        language = new ComboBox
        {
            Name = nameof(language),
            Items = ["English", "Russian", "Romanian"],
            SelectedIndex = 2,
            VisibleCharacters = 20,
        },
        new GridCell<Button>
        {
            ColumnSpan = 2,
            Content = save = new Button { Text = "Save", HorizontalAlignment = HorizontalAlignment.End },
        },
    ],
};

save.Click += async (s, e) => await SaveAsync(language.SelectedItem);
```

- `Controls` accepts a collection expression; its children are moved into the container's own collection. `Controls = { ... }` and later `Controls.Add` also work. Adding a control that already has a parent throws `InvalidOperationException`.
- Initializers run in source order: `Items` before `SelectedIndex`, or the index is out of range and throws.
- Events are attached after construction through the captured locals; C# does not allow `+=` inside an object initializer.
- Sizes are logical units: `Size = new(120, 32)`. Text-entry controls and `ComboBox` have `VisibleCharacters`, a width in average characters of their font, for fields sized by content.

---

## 13. Coordinates and DPI

- Geometry is in logical units: 96 units per nominal inch.
- Each window has one scale, such as 1.0, 1.25, 1.5 or 2.0. The platform layer converts native input into logical coordinates; the renderer converts logical geometry into physical pixels.
- Controls have no DPI state of their own. A scale change invalidates style, measure, text and painting; authored logical sizes are kept.
- Controls have translation and clipping only: no rotation, skew or independent scale. Rectangles stay rectangles, which keeps hit testing, clipping and damage tracking exact. A control may draw arbitrary shapes inside its own canvas.

---

## 14. Rendering

### Frame

After a turn, a window with pending work runs one frame:

1. **Style:** resolve inherited values (theme, font, colours, enabled, visible) for marked subtrees.
2. **Preparation and layout:** resolve declared resources and source ranges as needed before measure/paint, then measure and arrange from the highest invalidated control. Preparation belongs to the shared owner, not per-control file I/O.
3. **Damage:** add the old and new painted bounds of every control that moved, resized, appeared or disappeared.
4. **Paint:** for each damaged region traverse visible control composition and children, with common translation, clipping and background/content/overlay order.
5. **Present:** hand the damaged regions to the platform layer.

Idle windows draw nothing. Animations and the caret invalidate only when something visibly changes. A native request to repaint an unchanged window presents the existing image without calling any control.

`GPUWindow` uses the same CPU layout and control raster, composited over a desktop OpenGL scene. Its
`ThreeJSView.BeforeLayout` callback runs on the UI thread before layout and painting on every GPU frame attempt, without
the graphics context current; a discarded frame may retry it. `BeforeRender` runs synchronously with the context
current after control rasterization. `Releasing` runs with the context current before the surface closes. Finish scene
resource work inside those callbacks and return completed `ValueTask` values.

During synchronous control painting, `GPUWindow.WithGraphicsContext` can establish its window context around an
on-demand synchronous function that returns a context-independent result. Cache the result and call it only when a
visible item needs a missing GPU resource. The operation restores an enclosing live SoloUI window context, including
when the function throws. With no enclosing SoloUI context, the window context can remain current. It does not save or
restore external native contexts. A callback does not pump an event loop, mutate controls or switch contexts behind
SoloUI.

`Window.CreateOffscreenContent` runs a detached control tree through this same retained frame owner with a managed
destination instead of a native surface. Its size and scale follow an arranged viewport in the owning window. It has
independent damage and raster storage, receives no input or focus, and creates no native window. Completed-paint events
follow successful raster completion; model changes alone do not emit them. Disposing the presentation detaches its
borrowed content, and disposing that content or retiring the owning window ends the presentation.

### Painting composition

The renderer supplies each visual primitive with a borrowed synchronous PaintContext: Canvas, control-local damage/clip, resolved theme/font and surface scale. Controls declare their composition instead of overriding OnPaint. CustomPaint and PaintBox.Paint use that same immediate Canvas boundary. They do not introduce a parallel rendering implementation.

- Stateless shapes may be values/helpers; retained Text/layout/interaction state exists only where needed. Fast rectangle/glyph kernels are not replaced by a mandatory general path.
- Children are clipped to the declared parent viewport. Fixed borders/headers/overlays remain outside movable Scroll content.
- Overflow such as shadows is declared for damage. Focus rings follow actual keyboard receipt.
- Invisible/out-of-damage parts do no drawing. No part retains an evictable cache buffer beyond its synchronous lease.
- Failed preparation/drawing submits no partial frame. A later essential-resource exhaustion ends Run with ResourceUnavailableException; programming/custom-paint failures keep the exceptional boundary. Retaining the last native presentation requires no promise of CPU-buffer rollback or extra full-frame copy.

### Scrolling

Scrolling moves the existing pixels and repaints only the newly exposed strip. Content fixed above the scrolled area, or translucent over it, is invalidated so it repaints correctly.

One Scroll primitive owns offset, clamping, wheel consumption and bar synchronization for every scrolling control. Its viewport has explicit movable content and fixed decoration. Pixel copy is permitted only when that declared layer and backdrop prove correctness; custom painting without that contract repaints conservatively:

Custom controls that draw their own clipped viewport can adopt a `Scroll` part with child bars, configure the content and viewport sizes, and paint from its rendered offset. The owner arranges the bars outside the clip and routes wheel input through the part.

- A `ScrollView`'s default background role is the backdrop colour: the colour actually visible behind it, composited from the effective `BackColor` of its ancestors, nearest first, over each other until an opaque one is reached, which at the latest is the window's theme `Background`. A half-transparent black card over white therefore gives the scroll view the resulting grey, not the card's own translucent black, so it looks unchanged and is opaque.
- The walk crosses only composition declared to paint its background uniformly. Overlapping earlier content or unknown custom painting makes the backdrop unknown and forces repaint. Eligibility follows the actual primitive/layer contract, never a built-in widget type test. Plain Window composition qualifies; a custom background/overlay participates honestly in the same proof.
- Setting `BackColor` to `Color.Transparent` makes the scroll view transparent, so scrolling repaints. `Color.Empty` keeps its one meaning everywhere, unset, and returns it to the backdrop role.
- Move pixels only for an opaque uniform backdrop and a validated movable viewport with stable clip/overlap facts. Fixed decoration is not copied. Exact logical offset and rounded pixel displacement are distinct representations of the same scroll position, not independent owners.

### Presentation

The window image is the authoritative current picture. Each native buffer keeps its own pending damage; when a buffer becomes free, all damage it missed is copied to it, not only the latest change. Buffers still being read by the system are never overwritten. When every buffer is busy, damage accumulates instead of allocating more buffers. A resize replaces the image and starts with full damage; old buffers are released only after the system releases them. When native content is lost without a size or scale change, such as a popup surface an older compositor recreates to move it, or a lost graphics device, the backend reports it and the framework starts a new buffer generation of the same image: every buffer gets full damage and the authoritative image is presented again without repainting controls.

---

## 15. Canvas

The canvas is an immediate drawing API, borrowed only during a synchronous composition/CustomPaint/PaintBox paint call. Names follow System.Drawing's `Graphics`:

`Canvas.PixelSize(bounds)` reports the physical size produced by the canvas's current origin-aware edge snapping, the same rule used by `DrawImage`. It includes the full destination and is not reduced by the current clip, so a caller can create pixels at the size they will be drawn without a second resampling step.

| Group | Operations |
|---|---|
| Rectangles | `FillRectangle`, `DrawRectangle`, `FillRoundedRectangle`, `DrawRoundedRectangle` |
| Ellipses and lines | `FillEllipse`, `DrawEllipse`, `DrawLine` |
| Paths | `FillPath`, `DrawPath`, with move, line, quadratic, cubic, arc and close segments; strokes take line caps (butt, round, square) and joins (miter, round, bevel) |
| Shadows | A rectangle shadow with offset, blur radius and colour, computed analytically, for popups and dialogs that draw their own shadow |
| Text | `DrawString` with horizontal and vertical alignment, wrapping and trimming, `MeasureString`, and drawing a prepared `TextLayout` |
| Images | `DrawImage`, with destination and optional source rectangles and a sampling mode; the default sampling averages areas when shrinking below half size |
| Clipping | `Clip(rect)`, returning a scope that restores the clip when disposed |

- Colour and stroke width are passed directly. Canvas gradients use the small `LinearGradient` value. A reusable `RelativeLinearGradient` resolves its fractional endpoints against the entire paint shape, including during partial repair.
- Rectangle operations snap to physical pixels, so 1-pixel borders stay sharp at every scale. Rectangle edges use the layout's shared-edge rounding; stroke widths of rectangles and axis-aligned lines round to whole physical pixels, at least 1. Rectangle strokes stay inside the rectangle. Paths and ellipses are anti-aliased.
- The canvas draws at whole physical pixel offsets, because layout-rounded origins lie on pixel edges. Local geometry and clips map to physical pixels with the layout's shared-edge rounding applied to absolute surface coordinates, never rounded outward, so local drawing and layout agree exactly.
- `Color.Empty` is not a drawable colour: passing it to the canvas throws `ArgumentException`, because effective colour properties never return it.
- `DrawString` uses a size-limited framework cache of shaped text, so controls and table cells need no caching code.
- Text measurement is also available outside painting through the protected `Control.MeasureText`, which uses the same cache, so measurement and composition paint share the same preparation.

---

## 16. Pixel Format and Colour

- Every SoloUI bitmap and window image stores premultiplied BGRA with 8 bits per channel, in sRGB encoding. This is the native presentation format on Windows, macOS, Wayland (ARGB8888 shared-memory buffers) and X11 (32-bit visuals), so presentation is a copy without conversion.
- Blending works on sRGB-encoded values, the convention of web browsers and design tools, so translucent colours match designers' expectations.
- Public colours are `System.Drawing.Color`, straight alpha. They are premultiplied when drawn.
- Rendering is SDR only.
- The same complete inputs (fonts, text configuration, geometry, scale, drawing operations) must produce the same image on every platform within small, specified numerical tolerances. Byte-identical output across CPUs and platforms is not required.

### Portable rendering references

The independent reference fixtures render through `PaintBox` and `Canvas` at scales 1, 1.25, 1.5 and 2. Compare stored premultiplied BGRA bytes. Opaque output alpha, clip exclusion and unaffected exterior pixels must match exactly. The following bounds apply to the named fixtures, with no allowance carried over to other content.

| Fixture | Required agreement with the reference |
|---|---|
| Clipped triangle | Exact full-coverage pixels. At partial-coverage edges, each colour channel may differ by one code value from the analytic polygon/pixel intersection. |
| Disk | Exact exterior when the pixel's nearest point is at or beyond the outer radius. Exact full coverage when its farthest point is at or within the circle inset by 1/64 physical pixel. Between those cases, each colour channel stays within the coverage envelope of the two concentric circles sampled at 16 physical row midpoints, with one code value allowed for rounding. Report error against the ideal circle separately. |
| Component Showcase Drawing cubic stroke | For the five-unit round stroke, an independent 1024-chord capsule enclosure bounds centreline and stroke-outline error. Separate whole-square certificates require exact 0 coverage outside and 255 inside. For edge pixels, the coverage byte stays within the outward-bounded capsule envelope sampled at 16 row midpoints per physical pixel and rounded to bytes. Report geometry, sampling and coverage rounding separately. Diagnostic maxima grant no allowance. Same-mask BGRA stores, clip exclusion and every sparse repaint pass remain byte-exact. |
| Controlled rectangular glyphs | Exact pixels from the independent outlines and advances, snapped baseline, horizontal phases and grayscale coverage transfer. |
| Bundled Inter Regular | Exact exterior and full-coverage pixels for the unhinted H. At its edges, each colour channel may differ by one code value from the independent outline integrated at 16 physical row midpoints and passed through the grayscale coverage transfer. Report ideal-outline differences separately. The matched HarfBuzz advance references for `AV`, `office` and decomposed `é` must agree exactly. |
| Premultiplied image | Exact alpha and exterior. Each BGR channel within the clipped destination may differ by one code value from the double-precision sampling and source-over reference for the bilinear and mixed area/bilinear cases. |

### Conditional polygon coverage

For a finite device-space polygon, sampled coverage is the mean filled
width in the clipped pixel at the 16 physical row midpoints. Use the
selected fill rule, exact half-open edge activity (top included, bottom
excluded), and grouped coincident crossings. With exact active edges and
winding signs, enclose each crossing and take the union of those intervals
within the clipped pixel. Where crossing positions relative to a point
are certain, winding or parity determines membership. If the known filled
width outside the union is K and the union width is U, the row width lies
in [K, K + U]. Average the row bounds. If activity cannot be resolved,
use the full clipped row width as uncertainty unless a tighter enclosure
is proved. Curves and strokes need separate bounds on filled membership
that account for flattening and topology. Certify whole-square exterior
and interior separately.

Continuous pixel area is the integral of clipped filled width. For width
function f with bounded total variation, the midpoint area error is at most
min(1, TV(f)/32). Finiteness alone gives no useful universal area tolerance.
Thin bands around all 16 sample rows can cover each sample fully while
their continuous area approaches zero.

Cross-platform byte agreement is certified when outward bounds on both
platforms' calculations, including transform, crossings, accumulation and
quantization, give the same single coverage byte. The exact reference
rounds a half-code tie upward. An interval that straddles a byte boundary
does not certify a unique byte. Named fixture allowances apply as listed.
Same-mask BGRA stores and clip exclusion remain byte-exact. Each sparse
pass must match full repaint inside damage and preserve prior bytes outside.

### Repeated solid source-over

Hold the ordered solid draws, coverage bytes and initial stored destination
fixed when comparing source-over.
Let `C` be a straight encoded-sRGB channel byte, `A` the source alpha byte,
and `M` the coverage byte. Use `C = 255` for the alpha channel. With nearest
integer rounding `R`, define:

```text
m = M/255
u = A m
P = R(C A/255)
S = R(P m)
Q = R(u)
k = (255 - Q)/255
```

The next stored channel byte is `S + R(k D)`, where `D` is the previous
stored byte. Independent same-mask evaluation of these stores must match
exactly. A continuous reference uses `C u/255 + (1 - u/255) V`, where `V`
is its previous real channel value. Starting from the same stored
destination gives zero initial error. Count each draw that reaches the pixel,
including a straight-colour backdrop drawn over transparent storage.

Let `r(x) = R(x) - x`. The earlier error is multiplied by `k` at each store.
For B, G and R separately, and for alpha, propagate the following bounds
using the previous `D` and `V`:

```text
B_BGR,next = k B_BGR,previous + m |r(C A/255)| + |r(P m)|
             + |u - Q| V/255 + |r(k D)|
B_A,next   = k B_A,previous + |Q - u| (1 - V/255) + |r(k D)|
```

For alpha, `P = A` and `S = Q`, so source and transmission rounding share
one residual. Each integer product divided by 255 has at most `127/255`
of a code value of rounding error. If the continuous result is rounded
once for comparison, add the magnitude of that final rounding residual.

The repeated overlap fixture uses six repetitions of three translucent
draws and a translucent backdrop. The independently calculated bounds and
measured errors below are maxima over all pixels and channels in that
fixture, in channel-code units.

| Scale | Calculated storage bound | Measured storage error |
|---|---:|---:|
| 1 | 10.1473 | 5.6799 |
| 1.25 | 8.0580 | 6.5500 |
| 1.5 | 8.6468 | 5.2488 |
| 2 | 8.8757 | 5.0617 |

Report geometry sampling and coverage-byte quantization separately from
BGRA8 storage. Geometry can produce an exact half-code tie, as in the
scale-1 clipped triangle at pixel (26,12), where the midpoint coverage is
127.5 codes. Apply the named geometry allowance and use the actual
coverage byte for the store comparison. The integer products divided by
255 in the store cannot produce an exact half-code tie.

Clip exclusion is exact. Sparse repaint of the same ordered scene from
the same starting pixels must match full repaint byte for byte inside
damage and preserve the previous bytes outside it.

---

## 17. Text

- Left-to-right scripts are supported, including complex left-to-right scripts such as Devanagari and Thai. Right-to-left text is not laid out right to left.
- Font reading, OpenType shaping (substitution, positioning, kerning, marks, ligatures), grapheme, word and line-break boundaries come from the forked OneFont library.
- SoloUI owns line layout, wrapping, truncation, caret placement, selection geometry, hit testing and glyph rasterization.
- When a word does not fit on a line and has no break opportunity, it wraps at a grapheme boundary.
- The caret moves by grapheme cluster, never inside one. Word movement uses word boundaries.
- Font fallback is per grapheme cluster: the first font in the chain that has the character is used.
- Font files load lazily inside the framework. Families named by controls' `Font` are resolved during style resolution. A family first met inside `DrawString` or `MeasureString`, for example in a custom paint handler, is resolved on that first cache miss, which is the one-time cold preparation excluded from the performance targets; every later measure or paint of it does no I/O. The cold path blocks briefly on the UI thread: it never re-enters the loop, posts work or suspends, and the frame continues with the cached result.
- Application is the sole font subsystem owner: catalogue, registration when supported, loading, fallback, logical preparation and caches. Theme.Font/control overrides are immutable requests; there is no parallel static font service. Failed optional-family resolution is cached and falls back to the healthy default. Essential default readiness is verified before initial measurement/presentation; exhaustion is ResourceUnavailableException, never successful empty geometry.
- Control/custom-paint authors perform no I/O in paint. Retained Text/Rows prepare centrally; immediate DrawString/Measure retains the shared synchronous cold-resolution rule above, without reentry or suspension.
- Shaped text and rasterized glyphs are cached with size limits. Shaping a short table cell costs tens of microseconds, so caching is required for smooth scrolling.
- `DrawString`, `MeasureText` and the editing engine use an internal shaped-text representation whose storage the cache owns and recycles: an entry evicted to make room for new text lends its buffers to the new entry. Scrolling to rows not seen before, or typing new text, therefore allocates nothing in the framework once the cache's working set is warm.
- A public `TextLayout` is an immutable snapshot an application may keep, so its storage is never recycled. `TextLayout.Create` copies from the internal representation, allocating on a miss; this is an explicit request outside the drawing fast path. Snapshots it returns from its own small bounded cache are never reused for other text.
- `TextLayout` is the public prepared-text type: an immutable snapshot of shaped, wrapped text in logical units, with its size, lines, caret positions, hit testing and selection geometry. Caret positions carry an index and a `TextAffinity` (`Forward` or `Backward`), because at a soft wrap the end of one line and the start of the next share one index; hit testing returns a `TextHitTest` with the index, line, affinity and whether the point lies inside the text. It is created with `TextLayout.Create(text, font, options)`, where `TextLayoutOptions` carries the maximum width, wrapping, trimming, horizontal alignment, an optional maximum line count and an optional line height in logical units, where none means the font's natural metrics. `MeasureText` and `DrawString` pass the theme's line height for the control's font, scaled by the font's size relative to the theme's font size, so a 40-unit font gets 18 × 40 / 13 rather than a clipped 18; monospace text scales the monospace line height by the monospace font size, other families use the proportional ratio, and an explicit line height in the options is used as given. Layouts stay independent of theme objects. One creation path serves controls, `PaintBox` handlers and input code alike; it runs on the UI thread of a running `Application`, whose font resolution and shaped-text cache it shares, and may return a cached instance because layouts are immutable. Because text is not hinted, a layout is independent of scale; `Canvas.DrawTextLayout` rasterizes it at the drawing surface's scale.
- Text is rendered with grayscale anti-aliasing, never subpixel (LCD) anti-aliasing. Subpixel rendering cannot be blended over translucent backgrounds in a single-alpha pixel format, depends on each monitor's subpixel order and rotation, and gains nothing at high DPI.
- Coverage gets a gamma and contrast correction so small light-on-dark and dark-on-light text keep the same apparent weight.
- Baselines snap to whole physical pixels. Horizontal glyph positions keep fractional precision through a small number of cached subpixel offsets, so spacing stays accurate at every scale.

### Selectable text

Text selection flows across controls by default, like an HTML document. Each surface has one root reading sequence in declared control/content order; geometry hit-tests that sequence and never sorts it on resize. Text and styled inline RichText share the same source/layout/Unicode maps. A source commit adjusts every dependent view before application change handlers.

Control.TextSelectionBoundary declares one of four modes:

| Mode | Effect |
| --- | --- |
| Unrestricted | Default. Eligible text participates in the enclosing scope and selection may cross ordinary controls. |
| ControlAndChildren | A bounded scope containing this control's text and eligible descendants. |
| ControlOnly | A bounded scope containing only this control's own text primitives. |
| Disabled | This region does not participate in enclosing text selection. |

Nested explicit ControlOnly/ControlAndChildren scopes remain independent; ordinary unrestricted descendants do not escape a containing boundary. Editors declare ControlOnly. Row-selection views declare Disabled for text and their cell editors declare their own bounded mode. Activation controls declare Disabled by default to preserve press gestures; the application can deliberately change that mode. These are actual declared policies, not router widget-name exceptions. Tooltips still take no focus/input and cannot select text.

- A Text part joins its resolved scope automatically, including in an external custom control. Selection has one anchor/range/caret authority; Edit extends it rather than owning another range.
- Endpoints identify stable text members plus grapheme-aligned UTF16 offset and affinity, never a mutable member-array ordinal. Inline font/colour spans do not create new word/caret models. Block/cell/inline boundaries declare newline/tab/empty copy separators.
- Selection begins on threshold drag, double-click word or triple-click visual line. A plain display-text click still bubbles for activation. Core gesture arbitration gives item drag its declared priority, not behavior registration order.
- Starting a selection focuses the originating eligible control even if not a Tab stop. Crossing another control extends the range without moving focus. Ctrl+C/context Copy use the active scope through that origin; Select All covers that scope. Tab continues from the origin's normal tab position.

- In an ordinary unmasked TextBox or TextArea, a single left press held for 300 ms on visibly selected text starts a native Copy drag using the committed selection. An early release places the caret at the original click. Motion crossing the ordinary selection threshold first follows the existing gesture rules. A queued hold checks the original press after earlier input, and cancellation leaves the document unchanged.
- The built-in text context menu lists Copy, Cut, Paste, Select All, Deselect All and Undo in that order. Copy, Cut and Paste require clipboard support and check command eligibility. Deselect All clears the applicable range, keeping the editor's active caret and affinity. It leaves the document and undo history intact. Application-authored menus define their own items and order.
- One active range belongs to its surface. Genuine content-focus movement clears it; popup/menu navigation or deactivation retains it with inactive appearance. Keyboard navigation capture does not invent a second focus/selection system.
- Copy joins selected source slices in declared order. Hidden/detached/excluded text is not copied. Source deltas transform offsets; removing an endpoint member clears that text range. Reordering retains member identity; reflow never changes order. Text insertion follows range affinity, distinct from item-record selection which never selects newly inserted records automatically.
- Hit testing uses visible clipped caret geometry and scope boundaries. Expensive selection geometry is prepared lazily; no copied whole-document string is polled on every event/paint.

#### Observing text selection

Window and Popup each expose `TextSelectionChanged` as a `UIHandler<EventArgs>` event, a read-only nullable `TextSelectionRange` through `TextSelection`, and `GetSelectedText()`. The event sender is the owner of that surface. The event covers the one active range, including ranges spanning controls and editable ranges in a bounded scope. Record selection events remain on their item views.

- A range is an immutable value with scope owner, anchor, active end and a revision unique to that surface owner. Each endpoint identifies its control and stable text member, with a UTF-16 offset and affinity. Member identity identifies a particular presentation, so two Text parts displaying the same document can be told apart. A collapsed caret or absence of a range reads as null. A captured endpoint describes that revision and grants no live document or geometry access.
- Raise once per committed change to the observable range, including its direction, scope, selected members, order or text. This covers pointer drag, word/line selection, keyboard extension, programmatic selection such as Select All, explicit clearing, focus-driven clearing and text/tree mutations. Replacing selected text with different text of the same length still counts. Editing elsewhere without changing the range or its selected slices, a repeated drag position, release with the range unchanged and layout-only reflow do not count. Temporary inactive appearance from deactivation, menus or popups preserves range and revision. Retiring a live showing clears the old range through the same transaction. Terminal disposal retires subscriptions with the owner.
- Commit the range and update scope, caret and invalidation for every affected view before notifying application code. Reuse ValueChangeEvent and the shared observation policy. Pending handlers coalesce changes into a later notification of current state. There is no bubbling through selected labels or duplicate delivery for a shared source. Event args carry no text or borrowed positions. Range observation does not join selected strings or scan a whole source on every pointer move.
- Read `TextSelection` synchronously on the owning UI thread. `GetSelectedText()` returns an immutable copyable string from that same current range and uses the same slices, separators and password/copy exclusions as Copy. It returns an empty string when there is no copyable text and does not touch the clipboard. A handler can capture the range and string together before suspension. After an await it may use the captured string directly, or compare its revision against the live surface on the UI thread before applying results. Looking up a different current revision gives fresh state, never the old source contents.
- Observe selection state through this single event. Pointer claim, release and cancellation remain internal gesture boundaries. Ending a drag can leave its selected range intact, and keyboard/programmatic changes need no pointer gesture. No public SelectionStarted or SelectionEnded pair is required.

### Text editing

`TextBox` (single line) and `TextArea` (multiple lines) share one editing engine, which editable dropdowns and table editors reuse. It covers caret and selection, keyboard and pointer selection, word navigation, clipboard, undo and redo, IME composition, read-only mode, password display and scrolling. `TextArea` adds application-set coloured text ranges, which keep their positions as text is edited, and an optional line-number gutter, so syntax colouring for SQL or JSON lives in the application.

The `TextArea` gutter shows a one-based number at the first visual row of each hard line. Wrapped continuation rows are blank. The gutter follows vertical scrolling and stays fixed during horizontal scrolling.

Text remains an ordinary string property. Assigning it changes the one content source; reading it automatically returns current content without caller-managed snapshots. Optional TextDocument/TextSource and range operations support large/shared content. They are entry points to the same owner, not synchronized string/buffer copies. A string conversion may retain immutable initial storage and promote on edits; any reverse conversion returns current content and automatically performs necessary materialization, honestly counted as library work.

Committed content and undo belong to the document; each view owns layout/selection/scroll. Source dependencies update every view even if another surface's input route waits. TextChanged is a post-transaction coalesced current-state notification through an owned public mapping, once per owner/event, not once per Text observer. Setters only mutate the source. Ordinary handlers read Text normally; an application needing a fixed value across an await can retain that string without managing a framework lease.

IME preedit belongs to the view, not committed text/undo. A commit consumes its originating Edit preedit; all other active compositions on that source cancel before applying an external change, even outside their displayed preedit. Retire old native input revisions, transform ranges, dirty views and publish fresh native state only for the actual recipient before TextChanged delivery. Stale commits cannot use old surrounding-text offsets.

A synchronous stack-only source read lease supports internal/advanced range work and never crosses an await; mutation while borrowed is refused before changing content. Ordinary Text callers need no lease knowledge. Retained memory includes active entries, spare capacity, referenced source artwork/font bytes and in-flight leases; a bitmap-only cache budget is not a total memory bound.

---

## 18. Images and Icons

- `Bitmap` holds pixels in the SoloUI pixel format (section 16).
- PNG and JPEG are decoded by the forked StbImageSharp. Decoding is fuzzed and bounds-checked, because images stored in user data are untrusted. Embedded colour profiles are ignored.
- Decoding happens where the application calls it. An application that wants decoding off the UI thread does so on its own thread and posts the result back.
- Icons are bitmaps or SVG. SoloUI bundles the Lucide icon set, single-colour outline icons that take the theme's foreground or state colour.
- Bundled Lucide icons use a fixed 1.75-logical-unit output stroke after fitting the paths to the destination, at both `IconSize` and `SmallIconSize` and other requested sizes; the surface scale is applied afterward. This is a style of the bundled catalogue, not a general SVG stroke override: ordinary imported SVG keeps its declared stroke widths transformed normally with its geometry.
- One immutable `Icon` represents a bitmap snapshot or parsed SVG, shared by component icon properties and `Canvas.DrawIcon(icon, destination, color)`. Bitmap construction copies its premultiplied pixels, independent of later bitmap mutation or disposal. The supplied colour resolves SVG `currentColor`, including Lucide strokes; explicit SVG colours and bitmap artwork retain their own colours. The logical destination is an icon box, fitting the artwork with its aspect ratio preserved and centring it. `Lucide.Get` retrieves an icon by catalogue name. SVG import returns a typed `Result`; unsupported syntax is explicit rather than silently omitted. Raster caching is bounded and scoped to icon identity, size, scale and effective colour, using the common SoloUI rasterizer.
- The SoloUI rasterizer renders an SVG subset sufficient for icons: paths, basic shapes, stroke and fill, transforms and `viewBox`. Text, filters, CSS, scripting and animation are not supported.
- A rendered icon is cached per size, scale and colour.

---

## 19. Popups, Menus and Dialogs

- A `Popup` is a surface root, not a child control: like `Window`, it holds its own control tree in `Controls`, with its own focus, layout and frame state (section 4). It uses its owner window's theme, and a theme change in the window reaches its popups.
- Window.Popups tracks owned native presentations and closes them before the window host retires. A reusable menu/root belongs to its creator; each opening temporarily hosts it and releases that hosting on close without disposing the borrowed root. Owning Popup.Controls still disposes its actual owned content. One concrete control tree cannot be simultaneously hosted on two surfaces: reopening replaces the old opening; simultaneous presentations require separate presenters over shared action/data. References such as ContextMenu do not acquire ownership from the last window used.
- `Popup` members include `Controls`, `GrabsInput` (default `true`), `IsOpen`, `Open(anchor, side, alignment)` with `Below` and `Start` defaults, `Open(parent, rectangle)` in control-local coordinates, `Adjustments` (default flip and slide), `Close()`, `Opened` and `Closed`. `Closed` carries a `PopupCloseReason` (`Code`, `OutsideClick`, `Escape`, `OwnerDeactivated`, `Refused`, `OwnerClosed`). A popup is positioned relative to the actual presenter anchor or its rectangle, and the system may flip or shift it to stay on screen.
- `Open` returns `Result<PlatformException>`. Invalid arguments or an invalid owner/anchor relationship throw as programming errors. For a grabbing popup, capture the supplied invocation or the actual opening route's origin and validate it again before native creation. Missing, expired, incompatible or unsupported native authority returns a failed Result before issuing the open, including when an await leaves no usable origin. A pre-issue refusal creates no native showing and raises no `Opened` or `Closed` for that attempt. Native creation refusal likewise returns its failure. Non-grabbing popups, such as tooltips, can open without an input origin.
- A routed user opener uses the shared toggle contract. Activation of the same attached opener and trigger closes its current showing once. Neither the rest of that gesture nor an equivalent duplicate delivery may issue a replacement. A new activation can open again. The opener's hit area is independent of the placement anchor. A provider that delivers a press to SoloUI lets the shared popup layer route it before outside dismissal. A compositor dismissal without a routed gesture closes the showing but never suppresses the next independent input. Programmatic `Open` still opens or replaces the showing at its requested location.
- Once issued, a grab can still be refused by the compositor. That showing closes with `Closed(Refused)`. `Open` success reports that the request was issued, while final placement and compositor decisions follow asynchronously.
- A window has at most one grabbing chain, as Wayland requires. Opening a grabbing popup first closes, with `Code`, every grabbing popup of the window that is not its ancestor, so a second menu replaces the first. A grabbing popup opened from a non-grabbing popup, such as a dropdown inside a panel, joins the chain of that popup's nearest grabbing ancestor, or starts the window's chain, and is placed through the known offsets between them. The innermost popup of the chain holds the keyboard; without a chain the active window does. Non-grabbing popups never hold the keyboard.
- An open `MenuBar` keeps one grabbing root presentation when switching top-level titles. The initial open uses the actual owner input route. A title switch within that session can come from a routed navigation key or an actual hover over another title. Retire descendant submenus child-first, replace the borrowed menu contents, and update the popup anchor and size for the new title. The menu's creator retains ownership, and the bar retains transient keyboard navigation and the owner's content focus. A switch uses the existing presentation's placement path and any backend fallback. If it cannot issue, report typed refusal and preserve the previous presentation when it is still viable. Native refusal that ends the showing follows the normal popup close path.
- Closing follows the chain:
  - Closing a popup closes its child popups first, innermost first, as the native protocols require.
  - A click outside the whole chain closes the whole chain; a click inside a parent popup closes only the popups above it.
  - Escape closes only the innermost popup.
  - The owner window deactivating closes every grabbing popup.
  - Focus returns to the anchor when the anchor is focusable, as a `ComboBox` or dropdown button is, because the press that opened the popup focuses it anyway; otherwise to the control that had focus in the parent surface when the popup opened, as for a context menu on a label or a menu opened from a menu bar, whose items do not take focus. This happens only if that surface is still active. An inactive owner window is never reactivated; it restores that focus when it next activates.
- Menus, `ContextMenu`, the `ComboBox` and `DatePicker` dropdowns and tooltips are built on `Popup`. Interactive panels are ordinary popups.
- A typed ComboBox record binding uses display text for presentation and a unique stable key for committed choice identity. Preparation failures leave the current choices and selection in place. Replacement retains a surviving committed record by key, clears a removed record, and preserves the normal editable draft and popup behavior. Plain string choices retain their own text matching behavior.
- Tooltips are informative: their content never takes focus or input, and the pointer over a tooltip counts as leaving the host.
  - Every control has `ToolTip`, a `Control?` shown in a non-grabbing popup after the pointer rests on the control, and `ToolTipText`, a `string?` shorthand shown as a label; `ToolTip` wins when both are set.
  - A `ToolTip` control belongs to exactly one host: assigning a control already used as another host's tooltip, or attached anywhere, throws `InvalidOperationException`. Between showings it is detached, not disposed, and reused. Replacing the property releases the old content without disposing it; disposing the host disposes its current tooltip content.
  - A tooltip closes when the pointer leaves the host, on a press or key press, when the host is hidden, disabled or detached, and when the owner window hides or deactivates.
- Every control has ContextMenu, a non-owning reference opened by right-click or Menu key at the real presenter/focused origin. Each opening captures its target, showing/attachment and original invocation. Later reopening cannot retarget an accepted operation. Invocation initiates authority-sensitive work before retiring the chain and returns the actual task to one observer; native refusal is not collapsed into a veto or no-op.
- ItemView.ItemContextMenu can select an ordinary borrowed ContextMenu for an invoked item. A null result uses existing context menu routing. Opening and activation carry the same captured item and optional cell. Current resolution checks the original view binding and stable model identity, including after virtual controls recycle. Explicit nested menus, editors and applicable shared text selections retain precedence. The context gesture preserves selection and the logical focused item.
- Dialogs are windows shown with `ShowDialogAsync(owner)` (section 5).

---

## 20. Item Views

ListView, TreeView and TableView use indexed visible data with truthful read/query/edit capabilities. Data loading belongs to the application/provider; frame reads consume the currently available synchronous data and never start remote I/O.

- Shared record sources own stable record keys, field identity, values and saves. Each independently sorted/filtered view owns its ordered binding, query, loading/outcome and notifications. Two tables over one source can have different orders; explicitly sharing a binding shares order. Columns are view-owned and bind source-owned typed fields.
- Sort targets the binding; edits target captured record key/field/draft, never a later row index or a TableColumn object. Late old queries cannot replace a newer order. Reordered preserves membership; insert/remove/change supply identities; Reset may change membership but is not permission to discard recoverable selection.
- Selection and scroll anchors are view state independent of realized controls. Retain every identifiable old selected record through mutation/sort/reset. Inserting a record neither clears old selections nor selects the new record, including after SelectAll. Stable keys are not reused for a different logical record.
- SelectAll/ranges retain the selected membership/order through indexed snapshots, provider membership information or actual key mapping. Local adapters own that bookkeeping; ordinary callers do not. SelectAll does not synchronously copy ten million keys. Retained order maps/remapping cost real memory/query work, not a hidden frame scan; providers must supply the required identity/membership information rather than promise no-information preservation or silently clear it.
- Immutable simple-list adapters may use snapshot-position identity. Incremental insert/remove adjusts those positions without selecting inserted records; replacing a snapshot must follow any identifiable retained records rather than reassign old positions to different records. A source without cross-replacement identity cannot falsely claim that different records at equal indexes are the old selections.
- An in-memory collection binding for list and virtual item views takes records, a display selector and a unique stable key selector. It prepares text and an indexed order before publishing a replacement. Failed preparation preserves the prior publication. Views of the binding share its order and keep their own selections.
- Rows prepares/measures/paints visible cells and a bounded cache, including visible columns horizontally; no Control/primitive object per record. Text/icon reads occur when a record enters the cache or is reported changed, not every paint.
- Sorting and saving are real asynchronous operations with outcomes. Unsupported capabilities do not appear as completed no-op success. The old order remains usable during sorting. A cell editor retains its typed draft/ErrorText/Busy while save is pending.
- Public ICellEditor<T> and CellEditorBinding<T> work for built-ins and outside controls. Value is initial/last locally accepted typed value; incomplete textual draft remains in the one Edit source. CommitAsync validates and returns a typed payload; the record source owns the subsequent save. Failed save retains the draft; Escape cannot undo an accepted business write.
- TreeNode has Text, Detail, optional Icon, HasChildren, Children and IsExpanded with explicit membership. One async load serves truthful waiters; collapse during loading remains collapsed. Failure cannot publish partial children as success or replace the original failure. Visible rows update on changes, never rebuild per frame.

### Virtual control views

`VirtualListView` (one direction) and `VirtualGridView` (items flowing into rows) show items that are real controls, for rich rows such as a track with play and like buttons or an album tile, without creating a control for every item:

- The application gives the item count and a generator: called with the item index and a recycled control of the same kind, or none, it returns the control for that item. Reusing the recycled control makes scrolling allocation-free.
- Only items in or near the viewport are realized. Up to `CacheSize` realized items outside the viewport are kept for reuse before being discarded.
- Items have fixed or estimated sizes corrected by the common layout/Scroll authority. Realization fills the viewport by a progress/coverage condition, not an arbitrary number of measurement retries.
- The grid fills selected tiles from the theme's active or inactive Selection role and adds a contrasting leading marker above the realized content. Its keyboard focus cue appears above tile content when the grid itself receives keyboard input. A focused child keeps its own focus treatment. The tile viewport clips these marks without moving their edges.
- Virtual views consume the same ordered-binding/identity/change guarantees as painted views, not a second data-change model. Generators receive the captured record binding; order changes cannot retarget a live pending operation.
- The whole surviving visible set is marked before recycling entries that truly left it. Focus/selection and unfinished control-owned operations retain their original record binding; such a control is never rebound from A to B. A parked pending control costs real live-operation memory beyond the bounded idle CacheSize. Long-lived record work belongs to the application/data owner and need not retain a row. Cancellation does not prove arbitrary continuations stopped. Source replacement/reentrant generators invalidate old reconciliation before committing it.
- The generator runs during layout and must complete synchronously (section 6). Realized items follow every control rule; recycling an item detaches and reattaches it.

`ListView`, `TreeView` and `TableView` remain painted views for dense data and very large counts.

---

## 21. Platform Layer

The platform layer is the only place with native code. Each platform implements:

- the loop's wait, wake and native-modal operations (section 5);
- top-level windows and popup surfaces, size, state and title bar handling;
- input translation, including the input-method connection;
- display scale and its changes;
- cursors;
- presentation of the window image and buffer release;
- system appearance (light/dark, accent colour);
- system services.

### Capabilities

`Application.Capabilities` describes application-wide environment services and `Window.Capabilities` the operations a window supports, such as programmatic positioning, size requests, and user-driven moving and resizing.

- A capability reports support only. A window's current state, such as being maximized, adds its own restrictions, and user or system permissions are separate again.
- Checking a capability helps choose what to offer; it never guarantees a later request. Requests can still be refused, refusals are explicit, and the configuration the system confirms remains authoritative.
- Operations driven by the user take the original routed invocation, whether pointer, key, shortcut or overflow presenter. The actual surface/anchor remains intact; awaited preparation grants no newer authority. Native handles and input serials stay internal.
- Application support facts include ClipboardText, FileDialogs, OpenUrl and InputMethods; window support includes InteractiveMove, InteractiveResize, SystemMenu and ProgrammaticPositioning. They are not permission or live provider availability. Optional relative PlaceBeside requests return issued/refused without promising global coordinates; Wayland refuses positioning. `Window.RequestActivationAsync` asks the platform to activate the showing. Success means the request was issued, with native confirmation reported independently. Wayland needs the original routed authority or an activation token from the desktop service.

### System services

| Service | Notes |
|---|---|
| Clipboard | Application.Clipboard is an instance service. GetTextAsync returns its actual ValueTask<Result<string, Exception>>. SetText returns Result<ClipboardUnavailableException>. On desktop, SetText works from any code. Wayland uses the most recent input on the focused seat and returns `ClipboardUnavailableException` if the focus or input serial is unavailable. In a browser, synchronous SetText uses the current trusted copy or cut event. Built-in editor commands can await a browser clipboard offer. Denied or unavailable access returns a typed refusal. |
| Open and save file dialogs | Asynchronous (section 5); on Linux through the desktop portal. Static `OpenFileDialog.ShowAsync(owner[, options])` returns a `Result<string, Exception>`, `OpenFileDialog.ShowMultipleAsync(owner[, options])` a `Result<IReadOnlyList<string>, Exception>`, and `SaveFileDialog.ShowAsync(owner[, options])` a `Result<string, Exception>`. Cancelling is an `OperationCanceledException` error and a system failure a `PlatformException`, matched by type. The owner must be shown and is input-blocked while the dialog is open, restored on every path; a second dialog on the same owner throws `InvalidOperationException` |
| Open URL | Application.OpenUrlAsync returns actual ValueTask<Result<Exception>>. Success means the system accepted the launch, not that another application completed its work. Explicit cancellation/refusal is observed by the initiator |
| Font discovery | Application.Fonts is the sole owner of catalogue, supported registration, resolution, loading and caches; themes/control properties supply immutable requests |
| Desktop notifications | `Application.Notifications` reads live provider features and issues notifications for applications and the terminal. The returned handle names the same logical notification through accepted updates. Actions and closes are delivered on the application thread and retired on dismissal or replacement. An action can request window activation through the desktop's authority |
| Desktop status items | `Application.StatusItems.CreateAsync` registers an icon, tooltip and set of stable menu command IDs. Update replaces all three together. The callback receives the command ID or zero for default activation. The menu is native and disabled actions and actions from superseded menus are discarded. Disposing the handle or ending the application retires registration |
| Printing | Optional desktop service |

Windows desktop notifications use the shell's default activation and dismissal callbacks. Numbered buttons are available through compatible Linux notification daemons and macOS UserNotifications. macOS delivery requires a bundled application and system authorization. Linux status items require a session bus with a registered StatusNotifierHost. Headless and browser runs may report no desktop service.

Expected failures, such as an unavailable clipboard or a cancelled dialog, are returned, not thrown, as a `Result`:

- `Result<T, E>` is a `readonly struct` with `IsSuccess`, `Value`, `Error` and `TryGetValue(out T value)`. Reading `Value` of a failed result throws `InvalidOperationException`.
- `Result<E>` is the form without a value.
- `E` is an exception type (`where E : Exception`). The exception object is returned, never thrown, and callers match it by type, for example `OperationCanceledException` for a cancelled dialog or a SoloUI `ClipboardUnavailableException`. Messages are never parsed.

Programming errors, such as calling a control from the wrong thread, using a disposed object or passing an invalid argument, throw the standard .NET exceptions.

Native services require the running application/UI owner. Replacing clipboard ownership changes future offers but never truncates an accepted reader's transfer; that transfer retains its immutable payload until completion or reader/connection end. Provider loss completes affected requests without ending the display loop; an explicit retry may reconnect but never silently replays an accepted operation. Shutdown terminates service promises before releasing their transports. User work required before exit is awaited in Closing; no shutdown pump pretends arbitrary continuations ran.

---

## 22. Components

Every component follows sections 6–15 and 25.

### Windows and dialogs

| Control | What it does |
|---|---|
| `Window` | Top-level native window: title, size, state, its own theme, focus and control tree, and a cancellable async `Closing` event |
| `TitleBar` | Themed title bar with minimize, maximize and close buttons, a drag area and resize edges, used only where the system draws none |
| `Dialog` | Window shown with `ShowDialogAsync(owner)`, which completes with a `Result` of the `DialogResult` (`None`, `OK`, `Cancel`, `Yes`, `No`); setting `DialogResult` closes it through `CloseAsync`. Unhandled Enter activates `DefaultButton`, unhandled Escape activates `CancelButton` or closes with `Cancel`, and a system close gives `Cancel`. The owner and its popups are blocked until it closes; dialogs nest |
| `MessageDialog` | Static `ShowAsync(owner, message[, options])` with a title, standard buttons (`OK`, `OKCancel`, `YesNo`, `YesNoCancel`) labelled from `SoloUI.Strings`, and an information, warning or error icon, completing with a `Result` of the pressed button's `DialogResult`. The message wraps and the dialog grows with it up to the size the system suggests; a longer message scrolls, and the buttons stay at the bottom, visible at every window size |

### Display

| Control | What it does |
|---|---|
| `Label` | Read-only text with alignment, wrapping and truncation |
| `LinkLabel` | Underlined text action using the theme Primary color, adjusted toward Foreground for legibility, with ordinary focus, disabled state and shared `Press` and `Click`. The application supplies the action, including any external URL request. Optional ShowNewWindowIndicator puts the external-link icon beside the caption, within the same hit and focus target |
| `NavigationHost<TRoute>` | Owns typed route history for a window or pane. Its view installs the prepared page and advances history together. Failed or superseded preparation preserves the page and Forward entries. Traversal restores focus by a stable page-local name. Unhandled Browser keys and completed Back or Forward button gestures choose the nearest eligible view |
| `Image` | Shows a bitmap with fit, fill, stretch or original-size modes |
| `Separator` | Horizontal or vertical dividing line. Unset alignment stretches along the rule and starts across it. Explicit axes and their resets follow ordinary alignment. Menus fill horizontally and toolbars center a 16-unit vertical rule. |
| `ProgressBar` | Progress as a fraction, or an animated bar when the amount of work is unknown |
| `StatusBar` | Bottom bar with text segments |

`NavigationHost.FromFactory` adapts synchronous page creation to the same navigation contract. A factory exception is returned as the failed navigation result. The asynchronous presenter continues to receive the cancellation token and return its preparation result.

### Actions

| Control | What it does |
|---|---|
| `Button` | Clickable text and/or icon; styles map to theme roles (Primary, Secondary, Destructive) plus Ghost, transparent until hovered, for toolbars and icon buttons; Busy while an async click runs |
| `ToggleButton` | Button that stays pressed or released |
| `Toolbar` | Arranges controls in a row. Actions that do not fit move into an overflow menu, and other controls flow into additional measured rows |
| `MenuBar` | Top menu row with keyboard access through Alt and underlined access letters |
| `Menu`, `MenuItem` | Dropdown menu, a container of `MenuItem` and `Separator` controls in a popup. A `MenuItem` is a `ButtonBase` with `Text`, where `&` marks the access key, an optional `Icon`, `Checked`, a `Submenu` and a `Shortcut`. Items under a window's `MenuBar` register their shortcuts in that window's shortcut table while attached, so the key and the item run the same `Click`; elsewhere the shortcut is only displayed |
| `ContextMenu` | Menu opened for a control on a right-click, following the platform convention of press or release, on the Menu key or on Shift+F10; a cancellable `Opening` lets the application fill or veto it, and `SourceControl` names the control that opened it |

### Choices

| Control | What it does |
|---|---|
| `CheckBox` | On, off or mixed, with a label |
| `RadioButton` | One option within a group |
| `Toggle` | On/off switch |
| `ComboBox` | Dropdown list of choices, optionally editable as text with autocomplete |
| `Slider` | Value along a range, by dragging or arrow keys |
| `NumericBox` | Number entry with up/down buttons, a range and a step |
| `DatePicker` | Continuous civil date entry with keyboard editing and a day, month, year and century popup |
| `TemporalPicker<T>` | Nullable DateOnly, TimeOnly, DateTime, DateTimeOffset and TimeSpan entry. Text owns the draft. Alt+Down or the field icon opens a picker with proleptic Gregorian dates, signed durations, fractional seconds, kind or offset as appropriate. Apply accepts a validated value and Escape preserves the original draft. |

### Text entry

| Control | What it does |
|---|---|
| `TextBox` | Single-line editing with placeholder text and a password mode |
| `TextArea` | Multi-line editing with scrolling and wrapping, coloured text ranges set by the application, and an optional line-number gutter |
| `SearchBox` | `TextBox` with a search icon and a clear button; Enter raises a search event |

### Containers

| Control | What it does |
|---|---|
| `Panel` | Places children by Dock, Anchor or explicit position |
| `StackPanel` | Children in a row or column with spacing and cross-axis alignment |
| `Grid` | Auto-flowing rows and columns with separators; `GridCell<T>` for spans and fixed cells |
| `ScrollView` | Scrolls content larger than its area |
| `ScrollBar` | Standalone scroll bar, also the part used by scrolling controls |
| `SplitView` | Two panes divided by a draggable splitter |
| `TabView` | Pages selected by tabs: `TabPage` controls with `Text`, an optional `Icon`, `CanClose` and one `Content`. Closing raises the cancellable `TabClosing`, then removes the page and raises `TabClosed`; removal detaches and never disposes the page. Dragging a tab reorders it in the strip and shows it above the client content at the pointer's original grab point. Escape restores its prior order. Overflow scrolls with the selected tab kept in view. Optional `TrailingContent` takes its measured width after reserving room for headers and overflow and receives input as a normal control. The selected page still fills the body |
| `GroupBox` | Titled frame around related controls |

### Data views

| Control | What it does |
|---|---|
| `ListView` | Scrollable list with single or multiple selection |
| `TreeView` | Hierarchy with expand and collapse, children requested when a node expands, and keyboard navigation |
| `TableView` | Rows and columns with a resizable, sortable header, millions of rows, selection and in-place cell editing |
| `VirtualListView` | Scrolling list whose visible items are real controls made by an application generator, recycled through a bounded cache |
| `VirtualGridView` | Scrolling grid of generated, recycled item controls, such as album tiles |

The TreeView expander and the sortable part of a TableView header use the hand cursor. Column resize edges keep the resize cursor. Each sortable header reserves the indicator slot before sorting, so ascending, descending and clear states keep the same header text area and column geometry.

### Charts

`Chart` displays immutable keyed observations. Cartesian forms include line and area with gaps, scatter, and grouped or signed-stacked columns and horizontal bars. A Cartesian plot has one shared domain and one numeric value axis. Line and area accept numeric, calendar or ordered category domains. Scatter accepts numeric or calendar domains. Bars use categories. Linear or logarithmic scales apply to compatible numeric axes. Circular forms include pie and doughnut with nonnegative values. Empty data and zero circular weight show an empty state. Node-and-edge diagrams are a separate product scope.

A single indexed numeric line accepts finite values and optional null gaps. Zero-based positions define the numeric coordinates and the point identities. Null samples occupy their positions without connecting the adjacent runs. Explicit Cartesian observations keep their caller-defined coordinates and keys.

The chart supports labeled axes, automatic and fixed ranges, grid lines, formatting and culture, a legend, configurable marks and data colors, and optional point interaction and Cartesian pan/zoom. Chart chrome follows the effective theme. Explicit data colors retain their values. Stable series and point keys preserve eligible legend and selection state through replacement, including rolling samples. When Cartesian room is limited, the title, readout and axis captions can shrink to one effective font line while retaining the legend target band. Unformatted linear numeric axes use rounded steps that fit the visible range and display zero when visible and space permits. Authored formats and the independent point readout keep their existing semantics. Reject invalid model or axis combinations before publishing any new chart state.

Render through the shared control composition, Canvas and text preparation. Use one clipped arranged geometry for drawing and hit testing. Prepare visible samples and labels without controls per mark or warmed repaint and hover allocations. Interactive points and legends use ordinary focus, routing and event observation. One typed configuration atomically authors and resets the plot and its options, including compatible axis ranges. Runtime data ownership stays with the application.

### Overlays and drawing

| Control | What it does |
|---|---|
| `Popup` | Window-like popup surface root owned by a window through `Window.Popups`, hosting any controls, placed relative to an anchor; base of menus, dropdowns and tooltips |
| Tooltips | Any control's `ToolTip` content or `ToolTipText`, shown in a non-grabbing popup after a hover delay |
| `PaintBox` | Control with a synchronous-completion Paint event using the same Canvas as primitive composition; custom drawing needs no Control paint override |

### Input error state

Each checked and unchecked CheckBox indicator can use optional `Icon` artwork in the same arranged slot. Checked artwork defaults to effective theme Primary and unchecked artwork to the control's effective ForeColor. Each artwork and tint can be declared and reset independently. A state without artwork uses its standard indicator. The mixed state keeps its minus, and the same focus, activation and validation rules apply to all artwork. A disabled custom indicator has a muted outline around the artwork. Validation uses the Destructive outline.

Every input control (`TextBox`, `TextArea`, `SearchBox`, `ComboBox`, `NumericBox`, `DatePicker`, `CheckBox`, `RadioButton`, `Toggle`, `Slider`) has an `ErrorText` property. A non-empty value shows the `Destructive` border and the message below the control; an empty value clears it. Validation logic belongs to the application.

### Built-in text

Text the library shows by itself, such as "OK", "Cancel", "Copy" and "Paste", comes from the static class `SoloUI.Strings`, which holds English defaults. An application replaces any of them at startup, before building its interface. `NumericBox` and `DatePicker` use `CultureInfo` for presentation and input. The date picker's `CalendarMode` selects the civil calendar, and its value preserves the absolute day across mode changes.

Internal parts, such as the table header, splitter bar, tab strip and dropdown button, are built from these controls. File dialogs and the clipboard are platform services (section 21). Application-specific views, such as the browser's JSON inspector and SQL editor, are composed from these controls in the application.

---

## 23. Acceptance

### Library readiness example: a future SoloDB browser

A future browser would open databases without the application's own types, working from stored JSON, relation, index and file-storage metadata, and raw SQL. The library and controls must make these capabilities straightforward to compose and connect to application code. The browser itself is not to be implemented in the current work:

1. Open and create database files through the system file dialog, with a recent-files list.
2. A navigator tree: collections, indexes, relations and stored-file directories.
3. A document table handling millions of rows, with columns from JSON properties, sorting and filtering.
4. A document inspector: JSON tree and raw JSON editor with validation; insert, edit and delete inside a transaction, confirmed before commit.
5. Following relations to linked documents, with Back navigation.
6. A SQL editor with a results table and error display, and full-text search.
7. A stored-files browser: directory tree, file list, metadata, import and export, image preview.
8. Tabs and multiple windows, in the White, Black and Default themes.

### Integration scenarios

Each must work, demonstrated in the running application, not only in isolated control screenshots:

- Switching the theme, or the system light/dark setting, updates every control, including nested scroll areas, open popups and custom controls.
- Disabling an ancestor while a child holds pointer capture ends the press without activation.
- Removing a control repaints the content it covered, including overlapping translucent content.
- Resizing the window and changing the scale keep anchoring, docking and hit testing aligned with what is painted.
- Selection in a table survives scrolling and sorting.
- A Save button with an async handler shows Busy, ignores further clicks, keeps the window responsive and returns to normal when done.
- Closing a window with unsaved changes asks through an async `Closing` handler, without a nested loop.
- Typing in a text box while its async change handler runs loses no input and ends with one handler run for the final text.
- Scrolling a large table at 4K repaints only the exposed strip.
- Scrolling a `VirtualListView` of rich item controls recycles them without allocating per frame.

### Rendering consistency

Run the independent section 16 references with the same font bytes, shaping settings, geometry, scale and operations on each release platform. Report discrepancies by channel and pixel location, distinguishing edge and interior results. Compare complete BGRA frames between hosts and report those differences separately from errors against the analytic references. Verify native presentation on the release backends separately from the headless results. Existing exact rendering and decoding checks retain their own requirements.

### Performance targets

Measured on repeatable committed workloads on the development machine, covering framework frame work (style, layout, text, painting, rasterization and presentation handoff) and excluding application handler code and one-time cold preparation:

- **Required:** frames for 4K table scrolling, virtual list scrolling, typing and hover complete within 16.7 ms (60 frames per second), and typed text appears in the next frame.
- **Inspector:** on desktop hardware, each Inspector scroll step and full render must take less than 1 ms of UI-thread time, including presentation handoff, on native desktop and in Chrome and Firefox. Compare the same operations on unmodified windows across the documentation, Component Showcase and SoloTerm.
- **Goal:** the same 4K frames within 6.9 ms (144 frames per second), measured and reported.
- Steady-state frames allocate nothing in the framework, including frames that shape text not seen before once the text cache is warm; scrolling workloads therefore move through rows not yet cached, not only over cached ones. Ordinary Text access remains automatic; any framework materialization performed by a public getter remains library work and is reported honestly, not relabeled application allocation or made a caller-managed snapshot requirement. Allocations the application makes itself, such as row strings or explicit `TextLayout.Create` calls, are outside this measure.

---

## 24. Live Designer and Open Items

### Open items

- Numerical tolerances for inputs outside the portable reference fixtures in section 16.
- See [bundled fonts](src/SoloUI/Text/Fonts/UPSTREAM.txt) for the monochrome and colour emoji sources.

### Live designer

In a Debug project configured for the live designer, F12 switches the original window to a live design surface with selection, move and resize, per-edge anchors, insertion and deletion. Window Designer and Component Toolbox are separate companions, with positioning where the provider supports it and compositor placement on Wayland. Custom controls use the same public-property model.

The Component Toolbox uses the rendered specimen itself for click and drag. A click arms placement and shows the plus cursor in the Toolbox and the edited application window. The specimen shows an open hand before drag and a grabbing hand during drag. Direct drag carries the rendered specimen through the Toolbox and into the canvas. Separate Place and Drag buttons are excluded.

From the first visible motion, Toolbox placement and existing-control Move show the actual rendered content and relevant children at their proposed position and size. A border or resize handles may accompany the rendered preview. Outline-only feedback does not satisfy either operation. A successful edit uses ordinary layout, typed adoption and history. Cancellation leaves the author model and output unchanged. The actual Component Showcase Designer Demo is the acceptance route for both windows, with distinct visible checks for each and a complete authoring run through rebuild and reopen.

The designer uses the public immutable per-type tables and explicit session-local custom factories in section 25. Production runtime does not depend on its assembly. A normal window partial class is paired with a designer-owned partial containing `InitializeComponent`, which constructs plain controls and records the designer file with `CallerFilePath`. That file is pure output from the live designed objects, without source readers, parsing, Roslyn, or compilation. A short timer batches completed edits and rewrites changed output atomically, without a Save action. Double-click wires the default event in designer output and appends an empty named handler stub to the user partial, the only write to handwritten code. Restart uses the ordinary rebuilt project. Runtime-created controls remain inspectable without being exported. Explicit settings must remain distinguishable from inherited effective values, and design-owned event bindings from handwritten runtime subscriptions, so export does not change inheritance or duplicate application wiring.

---

## 25. Writing a Control

Library and external controls use the same public properties, composition, source, event and metadata contracts. Built-in names grant no privileged routing, scrolling, editing or designer capability.

### Construction and defaults

- Designable controls have public parameterless constructors. Constructors declare values and completely construct parts before adopting them; no overridable constructor callback registers a half-built part.
- Colours default to Color.Empty, Size is unset, Visible/Enabled are true, and padding/roles resolve lazily from the theme. Label has zero horizontal and one spacing unit vertical padding. Required effective theme/font/foreground are usable even detached. Constructors never freeze a resolved theme or font.
- A protected Composition adopts completed parts into Background, Content or Overlay layers. A part belongs to one control; a document/asset may be shared. Parts use the public prepare/measure/arrange/paint or behavior protocol, never another control/render tree. Default Box fills owner bounds; Text uses its content rectangle; compound layouts reuse Stack/Dock/Grid algorithms.

### Properties and values

- State lives at one authority. Protected VerifyMutable/property helpers enforce the receiving control's UI-thread/terminal boundary before any declaration or source mutation, then apply Affects. A live document does not prove its control is live.
- Typed setters validate arguments and declare invalidation. Public Text remains an ordinary string; specialized document storage is optional and shares that content owner. Required effective values do not require caller null fallbacks.
- A declared request is distinct from resolved value or native confirmation. TryGetDeclaredValue supplies the actual typed request plus presence; named reset methods clear it. Do not infer intent by comparing with a fresh instance or serializing an effective getter. State can request Maximized while its getter still confirms Normal.
- Text/Selection/ValueChanged describe current committed state, not historical snapshots. Native request properties confirm only after actual system configuration; known built-in refusals use the expected-operation policy, not fabricated confirmation.
- Names follow familiar meaning (Text, Checked, Value, Items); booleans are positive. Themes are immutable. Null/empty/default is allowed only for explicit absence/unset/transparent/decline semantics, never an unimplemented successful feature.

### Events

- Specific XxxChanged events cover user/framework state and primary content, raised only after actual change. Configuration such as font, padding, cursor and TextSelectionBoundary has no change event. An outcome returned by its operation, such as DialogResult, needs no separate change event.
- Public UIEvent stores supply Add/Remove and InvokeAsync; the caller awaits that one task. Raise transfers observation once to the setter policy. ValueChangeEvent adds nonconcurrent/latest-state coalescing. Protected hooks run first, then captured handlers in order; combined delegates are split. Neither field-like multicast delivery nor duplicate observation is valid.
- Source changes first commit/transform every dependent view and invalidate preparation, then the owned public BindChangeNotification mapping raises the owner's coalesced TextChanged once. Setters do not raise another copy. Typing/paste/undo/direct document edits use that same path. No polling synchronized string or per-Text-observer duplicate event.
- Event stores/arguments are registered with nonvirtual cleanup. Retiring an owner stops subsequent callbacks without pretending arbitrary started application work completed. Borrowed argument storage lasts until delivery ends.
- Structural content has no XxxChanged event. OnControlAdded/OnControlRemoved report net membership after the outermost tree operation and reentrant callbacks settle. Add/remove notifications alternate and match actual membership; transient add/remove round trips coalesce.

### Appearance, layout and drawing

- Built-in chrome uses theme roles/state colours/metrics and explicit overrides. Intrinsic photo pixels, SVG colours, charts and application content colours remain real content. A component's own shape constants remain local; shared product metrics come from the theme.
- Layout consumes logical available size/state, includes Padding and handles zero/unbounded constraints. The framework applies Margin, explicit Size and limits; one absolute-edge snapping authority handles surface pixels.
- Controls declare primitive composition instead of overriding OnPaint/OnPaintBackground. Background/content, children and overlays share one traversal/clip. Stateless visuals need no mandatory object per shape. Rows draws immediate prepared cells through the same kernels.
- CustomPaint/PaintBox.Paint is the synchronous custom Canvas boundary. No property mutation, layout reentry, file I/O or steady-frame allocation inside it. An asynchronously incomplete Paint handler is invalid. Unknown painting/motion semantics conservatively repaint rather than claiming scroll-copy eligibility.
- A self-contained custom control inside a `GPUWindow` may override `RetainOnMove` to reuse one moving subtree painted into a whole-physical-pixel layer. Keep its pixels local to the control and invalidate when its content changes. The default is no retention.
- Resource preparation is automatic before relevant measurement/drawing. Retained parts retain declarations/revisions, not evictable cache pointers; borrowed frame/source/cache storage expires after synchronous use. The shared immediate cold font-resolution rule remains explicit in section17.

### Input, operations and focus

- Public Press, Selection/Edit, Scroll and Drag facilities use fixed router phases and candidate arbitration after ordinary routed hooks/handlers. Composition order cannot steal capture. Hover/focus reads authoritative surface state; no widget-name router/frame exceptions.
- A custom control may override `IsPointerTransparent` when it paints an overlay that must pass pointer hit testing through itself and all its children. This changes pointer targeting only; the overlay remains in layout and painting.
- Press implements pointer and Space/Enter semantics, cancellation, eligibility and Busy/BlocksWhileBusy. Typed ActivationEventArgs carries a framework-created invocation context with actual presenter/anchor/cause. Programmatic invocation grants no native gesture authority. The visible proxy owns its gesture; the semantic source owns Click/eligibility/Busy and its actual ValueTask is consumed once.
- Public non-Click control operations use the same owner Busy lifetime via a finally-disposed lease; no second private Busy authority. BlocksWhileBusy may be explicitly disabled as in section8. A pending operation is never ended merely to recycle its control.
- Native-sensitive initiation/handoff occurs before retiring a needed presenter. Validate the managed call contract first, including drag arguments tied to the current live route (section 7). For a valid request, missing or unusable native authority returns typed refusal before issue. Awaiting preparation does not extend the original authority. Outcomes after issue follow the operation's own contract (sections 7 and 19). Clipboard has its separate instance-service seat rule.
- One active surface text range follows declared reading order and TextSelectionBoundary. Text parts join automatically. Selection/Edit share range/caret state; editors declare bounded modes, not internal exemptions. Transient menu navigation preserves content focus/selection while actual keyboard receipt, ring, caret and IME follow the current recipient.
- Built-in copy/edit capabilities return Result<bool, Exception>; no selection/unsupported action is a decline, not completed copy success. Their lazy menu belongs to the control and captures each invocation target. Keys/menu/toolbar use that same operation path, not a retained last-opened mutable target.

### Content, metadata and the external designer

Each effectively public control type declares one public static immutable typed `DesignInfo` table extending its base table and exposes it through the instance `Design` bridge. A type is effectively public when it and every containing type are public. Abstract control bases supply the table and bridge without a factory. A concrete designable control supplies a parameterless factory. Non-public page and structural helpers may inherit the base bridge. A helper participates in authoring when it declares its own table, overrides the bridge or is explicitly registered for authoring. A standalone model participates when it declares authored metadata or is exposed for editing by an authored content or registration contract. `TreeNode` and `TableColumn` each require their own model table.

Tables describe typed values with runtime getters and setters, `TryGetDeclaredValue`, reset and writers. They also describe named content collections and slots, non-owning references, event binding and the default event. Typed entries own declared-value detection and writer selection. The analyzer checks that a participating type's own public configurable properties and events have entries or explicit code-only reasons. An inherited entry covers a member that retains its base declaration. A leaf omits content entries. Runtime discovery uses the tables and explicit registration.

Content adapters use real public adoption/setter operations and preserve identity/order/ownership. Private caption/input primitives and internal child parts are not a second editable designer tree. An externally held Control reference is emitted as a reference, not a clone. A missing asset/value writer is not grounds to hide actual content. Built-in types and session-registered custom tables/factories are discoverable without an instance or assembly scan; production runtime does not depend on the designer assembly.

Generated InitializeComponent uses plain object construction, declarations, adoption, reference wiring and named ValueTask handlers last. It records its own objects/declarations/bindings and CallerFilePath; runtime confirmations/edits and handwritten subscriptions do not silently become startup declarations. A design edit uses the same runtime setter/content/event table, updates that saved declaration and atomically rewrites only changed output. Shared assets/objects emit once. No source reader/parser/compiler or arbitrary closure reconstruction is introduced. A known project-template partial-file contract permits safe handler-stub append; arbitrary unsupported source layout is refused rather than guessed.

Public design-surface hit testing, input interception and overlays use the same runtime owner/geometry pipeline. Public ICellEditor<T> works in an external assembly: initial/last validated Value, draft in the one input source, ErrorText, Busy, actual CommitAsync result and Cancel. The table owns created editor controls; the source owns the later record save by stable key/field.

### Lifecycle and resources

- Nonvirtual terminal cleanup marks the owner first, retires input/registrations, detaches/disposes children and dependent parts, runs own-resource Dispose(bool), and finishes framework/native cleanup even after earlier failures. Removing a part still required by another adopted part is refused before mutation. One original failure or occurrence-ordered aggregate is preserved; no protected framework-release override can bypass it.
- External surface subscriptions attach/detach with the surface. Source/presentation dependencies belong to the live managed composition and may survive temporary detachment, but terminal cleanup unregisters them. A shared source cannot retain a disposed presenter.
- Dispose(bool) releases actual owned assets/resources and chains intermediate own-resource overrides. Borrowed assets and temporary menu roots are not disposed by their current presenter. A cache budget includes active/spare/retained dependency bytes and in-flight users.
- Painted views create no control per record. Virtual views retain visible controls and bounded idle cache; focused/pending control-owned work retains its original binding at an explicitly accounted live-operation cost. Record-owned work need not keep a row alive.

### Delivery

Each complete control outcome includes public API/XML behavior, design table, guide/showcase consumer and appropriate affected headless evidence, with theme/scale/keyboard/lifecycle/error and warmed allocation coverage. This is outcome coverage, not a requirement to rerun a full suite or create a leaf checkpoint for each member.

---

## 26. Engineering Rules

### Build

Build settings live only in the repository's `Directory.Build.props`, `Directory.Build.targets`, `.editorconfig` and `BannedSymbols.txt`. Projects do not override or weaken them. Per-project differences that a project genuinely needs, such as unsafe blocks for `SoloUI`, the analyzer's `netstandard2.0` target, or tests without AOT analysis or documentation generation, are keyed by project name or test status in the root `Directory.Build.props`.

Reviewers check rules that require human judgment. Automated checks remain in the shared build configuration.

- Nullable reference types are enabled and every warning is an error.
- The shared build suppresses `CS1998` so an `async` method or lambda may complete without `await`.
- .NET code analysis runs at `10.0-recommended`, with code style enforced during the build and XML documentation generated.
- Every project is AOT-compatible, so trimming and AOT analyzers run.
- `ConfigureAwait` analysis (CA2007) is off: UI code must resume on the UI thread.
- The build also enforces: catching general exceptions (CA1031), unspecific exception types (CA2201), culture-dependent string comparison (CA1307, CA1309, CA1310), method complexity (CA1502), disposable ownership (CA1001), sealing internal types (CA1852), `ValueTask` misuse (CA2012), `async void` methods and lambdas (VSTHRD100, VSTHRD101), file-scoped namespaces matching folders (IDE0161, IDE0130), unnecessary usings (IDE0005), formatting (IDE0055), `_camelCase` private fields (IDE1006), and `LibraryImport` instead of `DllImport` (SYSLIB1054).

### Library projects

- **Banned APIs** (`BannedSymbols.txt`): threads, the thread pool, `Parallel`, `Task.Run`, `Task.Factory`, thread and system timers, blocking waits (`Wait`, `Result`), `ConfigureAwait`, `Console`, `GC.Collect` and `DateTime.Now`.
- **Declared public API:** every public symbol is listed in the project's `PublicAPI.Unshipped.txt` (RS0016, RS0017). A library project missing `PublicAPI.Shipped.txt` or `PublicAPI.Unshipped.txt` fails the build (SUI0007). Update it with `dotnet format analyzers <project> --diagnostics RS0016 --severity info`. A change to these files is a public API change and needs review.

### Source size

- A hand-written C# file holds at most **4000 code tokens**. Comments are not counted. Each identifier, keyword, literal and punctuation mark counts as one token, however long, so descriptive names cost nothing extra.
- Lines are at most 140 characters.
- Files are split by responsibility, never into arbitrary partial chunks. Names are never shortened and comments are never removed to fit.
- Generated `*.g.cs` files from committed generators are exempt.
- Forked third-party libraries are exempt; their projects set `SoloUIThirdPartyFork`. In the OneFont and StbImageSharp forks, method complexity (CA1502) is also reviewer-enforced, because their format and Unicode state machines follow the order of their specifications; every other check applies to forks. Edits to a forked library concern only that library's own purpose, such as adapting it to SoloUI formats, fixing it or hardening it. SoloUI logic stays out of forks.

### Suppressions

No diagnostic is suppressed or weakened without reviewer approval and a specific reason. Fixing the code is always preferred.

- Forbidden in source: `#pragma warning disable`, `#nullable disable` and `#nullable restore` (all enforced by the build), and the null-forgiving operator `!`, including `default!` and `null!` initializers.
- Configuration may add `CS1998` to the shared `NoWarn`. Other `NoWarn` additions, severity reductions and analyzer removals require a transfer to reviewer enforcement as described under Build.
- An approved suppression is an assembly-level `SuppressMessage` in the project's `GlobalSuppressions.cs`, with a precise target and a justification of at least 20 characters stating the reason (enforced by the build), so every suppression is visible in one reviewed file.

### Native and unsafe code

- `unsafe` code and native interop exist only in files under a `Platform` folder, enforced by the build (SUI0006). They use `LibraryImport`, and the library disables runtime marshalling.
- A forked library that needs `unsafe` code is converted to bounds-checked spans as part of its hardening.

### Errors

- Expected failures are returned as `Result` values carrying an exception object (section 21).
- Programming errors throw standard .NET exceptions: `ArgumentException` and its subclasses, `InvalidOperationException` and `ObjectDisposedException`.
- General exceptions are caught only at three boundaries, each through an exact-target approved suppression:
  - the framework's event boundary, which routes them to `Application.UnhandledException`;
  - a native callback entry in a platform backend, because an exception must never unwind through native frames. The callback keeps the original exception and the backend surfaces it unchanged at the next managed boundary, where it follows the ordinary path.
  - a cleanup guarantee, where the framework owes several callbacks or disposals that must all run, such as `OnAttached` and `OnDetached` notifications across a subtree or disposing children. Each exception is captured, the remaining owed work still runs, and then the failure is rethrown: the original exception unchanged when only one occurred, or an `AggregateException` holding all of them in the order they occurred, as `CancellationTokenSource.Cancel` does. Nothing is swallowed.

### Namespaces

`SoloUI.Inspection` owns the supported in-memory application and the shared live development inspector. It reads the
existing control tree and typed design declarations, validates control/record lifetimes, distinguishes routed input
from semantic actions and direct edits, and observes successful presentation versions. Serialized references include
their session identity. Development attachment is explicit and omitted from ordinary builds. Active native inspection
uses the existing bitmap presentation path for truthful capture; retiring its last session restores direct raster
eligibility. The [inspector guide](docs/inspection.md) defines the public operations and transport.

| Namespace | Contains |
|---|---|
| `SoloUI` | `Application`, `Window`, `Control`, `Theme`, `Result`, `Strings`, events and the shared layout types such as `Edges` |
| `SoloUI.Input` | Keys, modifiers, pointer, cursor and drag types and their event arguments |
| `SoloUI.Controls` | Every component, including containers and item views |
| `SoloUI.Drawing` | `Canvas`, `Bitmap`, paths, gradients |
| `SoloUI.Text` | `Font`, text layout, caret, selection and editing types |
| `SoloUI.Visuals` | Composable visual parts such as `Box`, `Text`, `IconPart` and `Rows` |
| `SoloUI.Inspection` | In-memory application, development inspector, state, reversible edits and capture |
| `SoloUI.Platform` | Internal: the platform interface and every backend namespace |

Namespaces match folders, as the build requires. Type names are unique across the public namespaces, so importing all of them never needs an alias. The package adds all public namespaces as implicit global usings for projects with `ImplicitUsings` enabled, so applications and custom controls need no `using` lines; `SoloUIImplicitUsings` set to false turns this off. `SoloUI.Drawing` types share names with types in `System.Drawing.Common`; SoloUI references only `System.Drawing.Primitives`, so the names do not collide unless an application also references `System.Drawing.Common`.

### Repository and packages

- The solution contains the library, managed forks, analyzer, Component Showcase, SoloDB browser and SoloTerm.
- The core and every platform backend are one `SoloUI` project, with each backend under `Platform/<backend>` and selected by runtime operating-system and session checks, so one build debugs every path. Forked libraries keep their own projects.
- The library packs into one NuGet package, `SoloUI`, built from this repository and containing the core and every platform backend. The backend matching the operating system and session is chosen when the application starts.
- The SoloDB browser consumes SoloDB through its NuGet package.
