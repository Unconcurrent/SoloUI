# SoloUI browser package consumer

This application references the SoloUI NuGet package and uses the same
order editor as the desktop package consumer. The browser page supplies
the DOM host and opens and closes the managed window.

The standalone project uses `Microsoft.NET.Sdk.WebAssembly`. For development inspection add
`-p:SoloUIEnableInspector=true`; the public library owns the attachment and the terminal client is in the package's
`tools` directory. See the [inspector guide](../../docs/inspection.md). Ordinary builds omit the inspector call.

Ordinary mounted windows expose the shared browser semantic tree independently of that inspector. Role/name clients
can discover buttons, the Order name and Notes fields, and indexed order rows. Focus a field before rediscovering
its active native textarea for filling. See [control descriptions](../../docs/control-descriptions.md) for bounded
record navigation, DOM operations and browser gesture limits.

Use the .NET 11 SDK and its `wasm-tools` workload. From the repository root, pack
SoloUI to a local feed and build or publish the browser app.

```powershell
$feed = Join-Path $env:TEMP 'soloui-browser-feed'
$version = '0.1.0-local.1'
dotnet pack src/SoloUI/SoloUI.csproj -c Release "-p:PackageVersion=$version" -o $feed
dotnet publish apps/SoloUI.BrowserConsumer/SoloUI.BrowserConsumer.csproj -c Release `
    "-p:SoloUIPackageVersion=$version" "-p:RestoreAdditionalProjectSources=$feed"
```

The project targets `net11.0` with `WasmEnableSIMD` and Release `RunAOTCompilation` enabled. Release publishes compile managed code ahead of time to reduce time spent painting and handling input. This increases the initial download. For quicker development publishes, pass `-p:RunAOTCompilation=false`.

The generated AppBundle includes the JavaScript adapter. Serve the entire
bundle from the same origin, including its `_framework` directory. Use
`application/wasm` for WebAssembly and a JavaScript MIME type for modules.

Use the order notes to test editing, composition and horizontal scrolling.
Select a passage and use the browser's Copy, Cut and Paste shortcuts. The
editor context menu can also request clipboard access.
Hold inside selected text for 300 ms, then drag from Order name to Notes
to copy it. Escape cancels and Ctrl+Z undoes an accepted insertion.
Open takes a JSON document with string `name` and `notes` fields. Save As
writes the draft at the time of the click to a file chosen in the browser's
writable picker. The editor reports completion after the write closes.
Both fields are validated before Open applies either one. Edits made while
Open is pending stay in the draft. Browsers without a writable picker report
Save As unavailable.

Preview opens an owned in-page dialog. Orders opens the sortable order
table. Back and Forward operate inside the order application. USPS shipping
requests a separate tab and leaves the embedded draft and history in place.
The page buttons close and remount the editor in the same WebAssembly runtime.
Appearance applies to the Order editor and its dialogs. System follows the
browser's current preference. Light and Dark use a fixed app theme. The
choice carries through closing and reopening the editor on the same page.
On a secure origin, click **Play cue** to play a PCM clip or **Play tone**
to start the streamed example. **Stop tone** stops it. A browser with Media
Session can expose the tone in its transport controls. Closing the editor
releases its player and media registration.
On a touch screen, tap **Orders** and swipe the table to scroll. Touch can
operate the order editor alongside mouse and pen input.
