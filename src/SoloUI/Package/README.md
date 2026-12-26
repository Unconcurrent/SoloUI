# SoloUI

SoloUI is a retained UI library for .NET 10 and later. It draws its controls with a CPU renderer. The package includes Win32, AppKit, Wayland and X11 desktop backends and an in-page WebAssembly backend. The X11 backend also runs on XWayland.

For a desktop OpenGL 4.1 viewport beneath SoloUI controls, see the runnable example in `docs/drawing/gpu-window.md`. The package also includes `docs/drawing/three.md` for scenes, meshes, instancing, asset loading and shaders in C#.

The package's `docs/inspection.md` guide covers the public in-memory host, live development inspection, input,
captures and reversible edits. This package includes `tools/soloui-inspect.mjs` and standalone C#/F#/browser examples in `samples`.

The package carries the Sologub MIT license at `LICENSE` and the applicable bundled-component terms under `licenses/`.

`docs/control-descriptions.md` explains shared semantic descriptions, custom control overrides and indexed records.
The inspector, Windows UI Automation, Linux AT-SPI, macOS NSAccessibility and the browser semantic projection read
this one authority. macOS exposes the documented text-selection and indexed table and outline relationships.
Broader accessibility conformance remains followup work. Script-created stock controls inherit the descriptions of
their underlying controls.

`docs/controls/runtime.md` covers control event lifetimes, transparent painted overlays, retained offscreen content,
page history and platform services.

Reference the `SoloUI` NuGet package in a C# application. On Windows, use an STA entry point so the application can initialize OLE on its UI thread.

```csharp
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var app = new Application();
        using var window = new Window
        {
            Title = "SoloUI",
            Controls = [new Label { Text = "Hello from SoloUI" }],
        };
        return app.Run(window).IsSuccess ? 0 : 1;
    }
}
```

## Browser WebAssembly

The library supports .NET 10 and later. The browser sample uses experimental NativeAOT LLVM for `net10.0`. Use the .NET 11 SDK, Node, Python 3 and an activated Emscripten 3.1.56 SDK. The package includes `Browser.props` and the complete project in `samples/SoloUI.BrowserConsumer`. The project imports the props file from the package root. Keep this layout or adjust the import when copying the sample. The compiler packages restore from the public dotnet-experimental feed.

The experimental LLVM runtime lacks the browser binding for `JsGlobalization.GetLocaleInfo`
([runtimelab #2557](https://github.com/dotnet/runtimelab/issues/2557)). Its compiler may still warn about this method.
After `startSoloUI` attaches the browser module, use `BrowserApplication.NativeName(culture)` for the language's
own name and `BrowserApplication.DisplayName(culture)` for the name in `CultureInfo.CurrentUICulture`.
Both use the browser's `Intl.DisplayNames`. For example, `ro-RO` gives “română (România)” natively and
“Romanian (Romania)” in an English UI. Localized spelling depends on the browser.

For this LLVM recipe, `Browser.props` fails the build with **SUI2001** on direct references to
`CultureInfo.NativeName` or `CultureInfo.DisplayName` in the executable or directly referenced project assemblies.
It checks managed metadata, including generated calls. It cannot check reflection, dynamic calls or arbitrary
prebuilt packages. `RegionInfo.DisplayName` is a different member and remains available, though reduced ICU data
may give a region code. Date and number formatting remain enabled.

Set the main assembly name to match the executable. Call `startSoloUI` before running the managed entry point. It shares the downloaded WebAssembly image with the audio worker. Each worker has its own runtime instance.

```javascript
import { dotnet } from "./_framework/dotnet.js";
import { startSoloUI } from "./soloui-browser.js";

const runtime = await startSoloUI(dotnet.withMainAssembly("SoloUI.BrowserConsumer"));
await runtime.runMain();
```

Publishing names the WebAssembly image by its content, `_framework/dotnet.native.<hash>.wasm`, so a server can cache it permanently, and records its size in `soloui-runtime.js`. To show download progress, pass a second argument: `startSoloUI(builder, share => bar.value = share)` receives the share of the image received so far, from 0 to 1.

Use `dotnet publish -c Release` and serve the published `wwwroot` directory. It includes the JavaScript adapter, control descriptions and Web Audio modules.

Call `BrowserApplication.Start()` from managed code, keep the
returned application for the runtime lifetime, and call
`browser.Mount(window, "editor")` with an ordinary `Window` and the
HTML id of a visible element with its own width and height. The host
sets the window's size and scale. Close the window with `CloseAsync()`
to unmount it. Mount another window into the same element to continue
using the application. Dispose the browser application on final teardown.

Mounted windows expose names, roles, state and supported actions through a transparent DOM projection without
enabling the development inspector. The bridge observes custom paint while its host is connected and retires with
that host/window. Indexed records stay bounded and keyed. Focus a textbox before editing its native input proxy;
keyboard, composition and undo continue through the existing editor. See `docs/control-descriptions.md` for record
navigation, DOM actions, browser gesture restrictions and the exact proof limits.

Windows, owned dialogs and anchored popups render into canvases inside
the page. The page controls placement, size and scrolling of the mount
element. Owned dialogs stay centered and fit within their owner's bounds.
Popup placement can adapt to the owner's client area. Browser
navigation outside the application retains its normal behavior. Inside
the mounted window, browser Back and Forward keys use the usual SoloUI
navigation routes. Text input, including preedit and commit, uses the
focused SoloUI editor. The provider uses bundled fonts and can open HTTP
and HTTPS URLs when the browser permits a new page. Absolute file-path
dialogs and operating-system drag return typed unavailability.

Browser clipboard actions and the editor's Copy, Cut and Paste commands
support plain text. Browser clipboard events supply their own authority.
The editor's context menu and `Application.Clipboard.GetTextAsync()`
can request Async Clipboard access from a focused SoloUI window. Denied
or unavailable access returns `ClipboardUnavailableException`.
Cut removes the selected text after the offer succeeds. The synchronous
`Application.Clipboard.SetText()` needs an active browser copy or cut event.

Start `BrowserApplication.OpenTextDocumentAsync(window, ".json")` directly
from a user action to read a selected UTF-8 file. It returns the displayed
name and text. `SaveTextDocumentAsync(window, "order.json", text)` needs a
browser with a writable file picker and completes after the stream closes.
Call both while the window is shown and the user activation is live.
A picker abort or retired showing returns `OperationCanceledException`.
A missing picker, permission refusal or file I/O failure returns
`PlatformException`. A commit already sent to the browser remains under
browser control when the showing retires.

Use `Application.OpenUrlAsync` directly from a user action to open an
absolute HTTP or HTTPS URL in a separate browser context. Success means
the browser accepted navigation. The destination loads independently.
Missing user activation, a blocked popup or a refused navigation returns
`PlatformException`. The embedding page keeps its location and history.

In the browser, hold a press inside selected text, then drag into a
writable SoloUI editor to copy it at the insertion caret. Escape or
losing pointer capture cancels the drag. This gesture transfers text
between SoloUI editors in the page. Browser-native HTML drag and drop
with other page content, tabs or desktop applications is unavailable.

Touch contacts stay with the canvas where they start. SoloUI handles
touch scrolling and pinch on controls that support those gestures. Browser
page gestures remain available outside the canvases. Losing focus or
capture cancels held contacts.

Publish the complete `wwwroot` directory including `_framework`. The HTTP origin
must serve WebAssembly as `application/wasm` and JavaScript as a module
MIME type.

## macOS desktop requirements

On macOS, create the application and call `Application.Run` directly
on the process main thread. Auto selects AppKit. Set
`Application.Backend` to `DesktopBackend.MacOS` before `Run` to select
it explicitly. Use a .NET 10 supported macOS release on Intel x64 or
Apple silicon Arm64.

AppKit owns the window title bar and native gestures. SoloUI exposes
relative window positioning, file chooser sheets, system clipboard
and appearance through its standard desktop APIs. Precise scrolling
and its momentum come from AppKit.

## Linux desktop requirements

`DesktopBackend.Auto` selects Wayland when `WAYLAND_DISPLAY` is
nonempty. Otherwise it selects X11 when `DISPLAY` is nonempty, also in
a Wayland session, as a nested compositor may offer only an X11
display. When neither is set it selects X11 if `XDG_SESSION_TYPE` is
`x11`, and Wayland in every other case. Set `Application.Backend` before `Run` to
choose Wayland or X11 explicitly. If startup fails, `Run` returns a
`PlatformException` for the selected backend.

Install these client libraries through the distribution. The names
below are the shared libraries loaded on Linux.

| Backend | Client libraries | Desktop |
| --- | --- | --- |
| Wayland | `libwayland-client.so.0`, `libxkbcommon.so.0` | A compositor exposing `wl_compositor`, `wl_shm` and `xdg_wm_base`. |
| X11 or XWayland | `libxcb.so.1`, `libxcb-xinput.so.0`, `libxcb-xkb.so.1`, `libxcb-randr.so.0`, `libxcb-render.so.0`, `libxkbcommon.so.0`, `libxkbcommon-x11.so.0` | A display with XInput 2, XKB, RandR 1.2 or newer and Render with an ARGB cursor format. If the display advertises MIT-SHM, install `libxcb-shm.so.0` as well. |

Linux file dialogs need `libdbus-1.so.3`, a session D-Bus connection
and a desktop portal providing FileChooser. Wayland IME requires
`zwp_text_input_manager_v3` and a configured input method in the
desktop session. X11 IME requires the optional `libxcb-imdkit.so.1`
client library and a usable XIM server.

With `ImplicitUsings` enabled, a direct C# package reference imports `SoloUI`, `SoloUI.Controls`, `SoloUI.Drawing`, `SoloUI.Input`, `SoloUI.Text` and `SoloUI.Visuals`. Set `SoloUIImplicitUsings` to `false` to write these imports explicitly. Keep the normal .NET implicit imports enabled if you still want them.

The package automatically loads its C# control-authoring analyzer. In a custom control, resolve chrome colours from theme roles and use the observed event stores. Keep layout changes, control mutation and file access outside `PaintBox.Paint`. Prepare the data before paint and complete the handler synchronously.

The package includes the managed font and image-decoding assemblies, embedded Inter, JetBrains Mono, Noto Emoji and Twemoji Mozilla fonts, and the Lucide icon catalogue. Third-party licenses and notices are under `licenses/` in the package.

Emoji use the bundled color font when Unicode requests emoji presentation and the font covers the cluster. Use U+FE0E for text presentation or U+FE0F for emoji presentation. The renderer supports OpenType COLR v0 layers with the first CPAL palette, including v0 records in newer tables. Other color glyph formats use the font's ordinary outlines when available. The bundled Noto Emoji family provides monochrome fallback.

On Linux, `WebView` uses the installed WPE WebKit 2.54 or later with WPEPlatform support on Wayland and X11. The Linux engine and its processes are supplied by the distribution. Other controls remain usable when WebView reports that the runtime is unavailable.

For Linux WebView input, page file inputs use the application file picker. Use the SoloUI `AllowDrop` and `DragDrop` APIs for application-owned desktop drops, since the WPE 2.54 embedding API has no external page drop operation.
