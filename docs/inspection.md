# Inspect and automate SoloUI

`SoloUI.Inspection` supplies a supported in-memory application and SoloUI's own live development inspector. Both use the same controls, selectors, state, input, edits and presented-frame versions. This interface does not depend on an operating system accessibility tree.

Reference SoloUI from your project. `HeadlessApplication` runs on the creating thread, creates no native windows and advances only virtual time. The caller owns its windows; dispose them and the host on that thread.

```csharp
using var host = new HeadlessApplication();
using var window = CreateOrderEditor(host.Application);
host.Show(window, new SizeF(390, 844), scale: 1);
var inspector = host.Inspector;
var table = inspector.Find("OrdersTable").Value;
var row = inspector.Reveal(table, 42).Value;
var state = inspector.Inspect(row).Value;
var point = new PointF(state.Bounds.X + 10, state.Bounds.Y + state.Bounds.Height / 2);
var selected = inspector.SendPointer(row, "Click", point);
var before = inspector.Capture(table).Value;
var edit = inspector.EditRowHeight(table, 34).Value;
var presented = await host.CompleteAsync(
    inspector.WaitForFrameAsync(table, before.PresentedFrame, TimeSpan.FromSeconds(1)),
    TimeSpan.FromSeconds(2));
var after = inspector.Capture(table);
var restored = edit.Restore();
```

Check `IsSuccess` before using each `Result.Value`; failures carry `InspectorException.Code` and a useful message. `CompleteAsync` drives an already-started operation to its virtual deadline without sleeping. `Advance` tests application timers independently of interaction. A frame wait observes a successful provider handoff, not physical display scanout. An unchanged UI does not invent a new frame to satisfy a wait.

Names are authored `Control.Name` values and need not be unique. `Find` refuses ambiguity. `Tree` lists actual windows, dialogs, popups and controls, including invisible state; it does not enumerate virtual records. It returns surface-relative logical bounds, viewport, scale, enabled/visible/focus state, selection count, focused record key, scroll offset, row height and presented-frame version. Browser snapshots also report the surface's page bounds for driver coordinate conversion.

State also exposes `role`, `popupRole`, `displayName`, `value`, `semanticState` and `semanticActions` from the shared
[`Control.Describe()` authority](control-descriptions.md). The role is independent of the CLR `kind`; the authored
`name` remains the selector. `text` uses the shared value when present, otherwise the display name. Sensitive values
and names remain masked. The semantic state/action fields contain the corresponding SoloUI flag values. Existing
inspector operation names and realized-row lifetime rules remain unchanged. `popupRole` names the associated popup's
meaning before it opens and is empty when absent. Ordinary browser role/name discovery uses the separate supported
[semantic projection](control-descriptions.md#browser), without opting in to inspection.

`Reveal` uses the source's indexed key lookup and returns a realized row. That reference becomes stale after recycling, scroll/geometry changes, source replacement or reordering. Reveal the key again instead of retaining a row slot. Stable control references survive property edits but refuse detachment or reattachment. State and selected keys, rather than row positions, are the witnesses for selection preservation.

`SendPointer`, `Key`, `Text`, `Scroll` and `Touch` inject through normal SoloUI routing. They are simulated input and do not supply browser permission or native user-activation authority. `Focus` and `Select` are direct semantic actions. `Edit` takes an existing public `DesignValue<TOwner,TValue>` and preserves its exact declaration, including absence/inheritance. `EditRowHeight` derives a `Window.Theme` variant using the existing `ThemeMetrics.RowHeight`; it adds no second table metric. An edit's `Restore` refuses to overwrite a subsequent application change or restore twice. Restore pending edits before retiring the session.

Delivered input can close a window, navigate away or recycle its row. Such delivery succeeds with `state.retired:true`; the other state fields preserve the last observed snapshot, and the reference itself remains stale. Discover the resulting tree for the next action. Invalid numeric requests return a typed failure and leave the protocol available for subsequent requests.

An input name is resolved once before delivery. Its result observes that same session/reference, even when navigation mounts a replacement with the same name.

`state.inputAvailable` reports the shared visibility, enabled, modal and routing decision used before input delivery. Focus ownership is checked separately for keyboard and text input.

`Capture` returns PNG bytes from successfully presented raster state. It crops a control or an explicit surface region, reports actual crop/scale/frame and can capture the in-memory provider's last changed damage with `changedOnly`. It refuses an unpresented image, an empty crop, or native HTML layers that are absent from the CPU image. Use the browser client's complete layered capture for native HTML. `Protect(control)` masks text, properties and pixels for that subtree; password fields are protected automatically. Use synthetic data in demonstrations.

## Opt in to live development inspection

For a browser package consumer, build with `-p:SoloUIEnableInspector=true` and call `browser.EnableInspector()` after `BrowserApplication.Start()`. The package target defines `SOLOUI_INSPECTOR`. The call is omitted from ordinary builds. No inspector endpoint exists until explicitly enabled, no server is started and browser disposal removes the attachment. Unused managed development APIs can be trimmed from production outputs.

For a native development application, call `InspectorSession.Enable(application, session => ...)` from the running UI context. It has the same conditional compilation boundary. The callback owns the session. While inspection is attached, native surfaces use the existing bitmap presentation path so capture reads the pixels actually presented; direct raster presentation resumes after the last session retires. This makes inspection unsuitable as evidence of the disabled native raster path's performance. `ServeAsync(TextReader, TextWriter, CancellationToken)` supplies the packaged newline-delimited transport over caller-owned streams; invoke it on the running UI thread. It resumes asynchronous input on the UI dispatcher, creates no listener or worker and leaves stream lifetime with the application. No access is enabled by an ordinary production launch.

The package includes `tools/soloui-inspect.mjs`, a dependency-free terminal client for Node 22 or later. Connect it to an explicitly launched development browser's DevTools page endpoint. For the packaged in-memory console or a native development process that serves standard input/output, use `--stdio EXECUTABLE` with optional `--args JSON_ARRAY`. It launches that explicit process with redirected streams; it does not send input to another terminal or user session. Do not attach to unrelated user pages.

```text
node soloui-inspect.mjs --cdp http://127.0.0.1:9222 --page PAGE_URL --request '{"operation":"tree"}'
node soloui-inspect.mjs --cdp PAGE_WEBSOCKET --request '{"operation":"find","name":"Orders"}'
```

Without `--request` or `--file`, the client reads one JSON request per stdin line and retains the connection. Targets and edits belong to the running inspector session, not the CLI process. `--out PATH` writes a capture's PNG and emits its metadata instead of its base64 payload. Output is structured JSON; exit codes are 0 for success, 1 for operation refusal and 2 for transport/invalid client requests.

## Structured protocol

Every request has `operation`. Select a control with `name`, or use a prior session `target`. Every response supplies `session`; include that identity in requests using a numeric `target` or `edit` reference. A reference from a previous application instance returns `StaleSession` even if the numeric ID has been reused. Responses contain `ok`, `path`, optional `state`, and a typed `error`/`message` on failure. `tree` returns `nodes`; `attach` reports protocol 1. Inspectors do not evaluate code supplied in requests.

| Operation | Additional request fields | Result |
| --- | --- | --- |
| `tree`, `attach` | None | Discovery or protocol identity |
| `find`, `inspect` | `name` or `target` | Actual state |
| `reveal` | `key` | A realized keyed-row target and bounds |
| `input` | `input`, with coordinates/text/key/contact as applicable | Routed input result |
| `focus`, `select` | Target (`select` requires a realized row) | Semantic action result |
| `properties` | Target | Effective values and exact declarations, supported editor types |
| `edit` | `property`, `value` | Edit reference, before/after and resulting state |
| `restore` | `edit` | Restored state or conflict |
| `wait` | `afterFrame` and/or `condition`, `timeoutMs` | Matching or last observed state |
| `capture` | Optional `region`, `changedOnly` | PNG and crop/frame metadata |

`input` supports `click`, `pointerDown`, `pointerMove`, `pointerUp`, `scroll` (`dx`,`dy`), `text`, `composition`, `keyDown`, `keyUp`, and touch down/move/up/cancel with `contact`. Keys use the `SoloUI.Input.Key` names returned by `attach.keys`, including `Down` rather than the DOM name `ArrowDown`. Keyboard `modifiers` combine SoloUI flags `Shift=1`, `Control=2`, `Alt=4`, `Meta=8`; the browser client translates both keys and flags. An unencodable browser key returns `Unavailable`. Text and composition accept committed `text`, preedit `composition` and optional UTF-16 `deleteBefore`/`deleteAfter`; real browser input supports committed text and IME composition but refuses surrounding deletion explicitly. Browser touch input preserves simultaneous contact identities. Coordinates are surface logical units; omission uses the target center. `condition` is `focused`, `visible`, `enabled` or `selected`; timeouts are positive and at most 60 seconds. Failures distinguish missing/ambiguous/stale targets, missing records, refusal, unavailable capabilities, invalid values, edit conflicts and timeouts.

The browser client defaults to real DevTools browser input and reports `browser-input`. Explicit `path:"simulated-input"` exercises the managed simulated route. Discovery always comes from SoloUI's inspector; browser input does not traverse accessibility APIs. Direct property changes report `direct-edit`, semantic focus/selection reports `semantic-action`, and inspection reports `inspection`. Do not present one path as evidence of another.

The JSON editor supports primitives, point/size/thickness, ARGB colors and common layout enums. Other valid declarations remain available through the typed .NET `Edit` API; the terminal reports them as unavailable instead of pretending to edit them.

## Package examples and phone emulation

`apps/SoloUI.PackageConsumer` contains the shared order editor and a newline-delimited in-memory console. Build with `-p:SoloUIInspectorConsumer=true`, then run with optional width and height arguments (`390 844` or `1280 800`). `apps/SoloUI.BrowserConsumer` uses the same order editor and enables the packaged browser inspector only in the opted-in build. Both reference the NuGet package, not project internals. Copy consumers outside the repository for package proof.

`apps/SoloUI.InspectorFSharp` is an ordinary F# package consumer. The same .NET inspector calls can be loaded into SoloRepl: keep the application service in SoloRepl and invoke UI inspection through the owning UI dispatcher. No private browser adapter or friend assembly is needed. SoloRepl integration does not move UI inspection or layout into the service layer.

Run phone checks in Firefox Responsive Design Mode or Chrome DevTools Device Mode at 390 × 844 and label their results **emulated**. Record actual browser version and DPR/scale. Desktop input and viewport emulation do not establish native phone keyboard, physical touch or device screen-reader behavior; those remain unverified unless directly tested. Hosting and publication are separate actions from building or inspecting a local package.
