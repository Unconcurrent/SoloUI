# SoloUI website

Home, the handbook and reference articles render as HTML and CSS. Each live example mounts its own window through `BrowserApplication`; the page uses one shared WebAssembly runtime. Home opens the live Designer workbench. Drag a control from the Toolbox, move it, or change it in the Inspector. The Designer mode switch and F12 run the same window and reopen its current design. Source examples in `Examples` are also the complete downloads.

Build from the repository root with the .NET 11 SDK, its `wasm-tools` workload and Node.

```sh
dotnet publish apps/SoloUI.Website -c Release -o artifacts/website-runtime
cd apps/SoloUI.Website/Site
npm ci
node build.mjs --runtime ../../../artifacts/website-runtime/wwwroot --output ../../../artifacts/website
```

The project targets `net11.0` and enables `WasmEnableSIMD` and Release `RunAOTCompilation`. Release publishes compile managed code ahead of time to reduce time spent painting and handling input. This increases the initial download. For quicker development publishes, pass `-p:RunAOTCompilation=false`.

From the repository root, serve the local output:

```sh
python -m http.server 8000 --bind 127.0.0.1 --directory artifacts/website
```

Serve JavaScript as JavaScript and `.wasm` as `application/wasm`. Keep the runtime modules beside `_framework`; the audio worker resolves its runtime from that directory.

The site builder reads the repository documentation and builds every indexed article. Shiki supplies one C# grammar and token color mapping for initial HTML and live generated source; shell and other fences retain their own languages. Text, layout and initial highlighted code do not wait for the runtime. A failed example does not serialize the remaining mounts.

In the Designer article, the Grid starts with two columns. Change Columns in the Inspector, try the checklist, and use Undo or Redo. The full generated partial is available through Copy and Download. Save it as `GridWindow.Designer.cs` beside `GridWindow.cs` to reopen the authored window.

Home's Components section mounts one responsive SoloUI window. Its named groups expose stock controls and the nested parts they actually use. The layout sample reflows a real grid, the draft counts its actual lines, and the build queue selects the record just added. The Designer article has a full workbench with the native Toolbox and Inspector, resizable browser panes, live declaration changes, and the exact generated partial. Home and the article share the same workbench.

`Site/catalog-layout.json` owns the specimen heights in group order. The .NET build runs Node to compile the tracks into the application. The site builder uses the same module for the CSS footprint, so a visitor's scroll position stays stable while the runtime loads or refuses to mount.

Live excerpts compare complete statement fragments emitted by the same partial writer, including multiline values and resource dependencies. Fragment identity uses authored names independently of C# spelling. Generated identifiers retain escapes only where C# requires them. Removed declarations are shown as comments; the full download remains the authoritative file.

The embedded terminal uses a local echo transport, not an operating-system shell. The Browser WebView hosts an inline document with persistent page-origin data; unsupported ephemeral sessions, external navigation and history remain explicit refusals. See the WebView reference for that provider boundary.
