# SoloUI

SoloUI is a retained UI library for .NET 10. Build windows and controls with C# objects, properties and events. SoloUI handles layout and CPU rendering. The platform provides window presentation, input and desktop services.

The desktop backends are Win32, AppKit, Wayland and X11, including XWayland. The browser backend mounts SoloUI windows inside a page using .NET WebAssembly. See the [package guide](src/SoloUI/Package/README.md) for runtime and native library requirements.

## Build and run

Use the .NET 10 SDK and run these commands from the repository root. Building or running SoloTerm on Linux or macOS also requires a C compiler and the system headers for its PTY helper.

```sh
dotnet build SoloUI.slnx -c Release
dotnet run --project apps/SoloUI.ComponentShowcase/SoloUI.ComponentShowcase.csproj -c Release
```

Run the Component Showcase in a graphical session to explore the controls, editing workflows and PDF export. Use `-c Debug` for the Component Showcase Designer demo. The [controls guide](docs/controls/runtime.md), [Canvas guide](docs/drawing/canvas.md) and [Designer guide](docs/controls/designer.md) cover the APIs used in the examples.

The [WebView guide](docs/controls/web-view.md) covers system engine availability, hosted documents and page dialogs.

The [inspector guide](docs/inspection.md) covers public headless tests and live development automation from .NET or a terminal.

## Use the NuGet package

Build a local package with an explicit development version. Use this same version and feed for the consumer projects.

```sh
dotnet pack src/SoloUI/SoloUI.csproj -c Release -p:PackageVersion=0.1.0-local.1 -o artifacts/package-feed
```

The [package guide](src/SoloUI/Package/README.md) includes a minimal desktop window. The [desktop package consumer](apps/SoloUI.PackageConsumer/README.md) shows how to restore from the local feed in a separate project and publish framework-dependent, trimmed and NativeAOT builds.

## Browser WebAssembly

The [browser package consumer](apps/SoloUI.BrowserConsumer/README.md) runs the same Order editor as the desktop sample. Install the `wasm-tools` workload and publish the consumer against the local package feed. Keep the entire AppBundle together, including `_framework` and `soloui-browser.js`. The [website project](apps/SoloUI.Website/README.md) is a separate source-built example with a Designer playground.

## SoloTerm

SoloTerm is the terminal application built on SoloUI's reusable [TerminalControl](docs/controls/terminal-control.md). Run it from a graphical desktop with:

```sh
dotnet run --project apps/SoloUI.Terminal/SoloUI.Terminal.csproj -c Release
```

The [terminal guide](docs/terminal.md) covers the app and shortcuts. The [installer guide](apps/SoloUI.Terminal/Packaging/README.md) describes the Windows release builder, Linux signed updates and macOS packaging, including each platform's tools and the paired framework-dependent and NativeAOT payloads.

## Licenses and notices

SoloUI and the first-party apps, samples and tools in its source distribution are [MIT licensed](LICENSE) by Sologub. This includes SoloTerm and its [QuickJS.Aot bindings](vendor/QuickJS.Aot/README.md). See the [distribution inventory](docs/source-distribution.md).

The [Wayland protocol definitions](tools/wayland/protocols) include their upstream notices. See also the notices for [OneFont and Unicode](src/SoloUI.OneFont/THIRD-PARTY-NOTICES.md), [StbImageSharp](src/SoloUI.StbImageSharp/LICENSE-MIT.txt), [bundled fonts](src/SoloUI/Text/Fonts/UPSTREAM.txt), [Lucide and Feather](src/SoloUI/Drawing/LucideAssets/LICENSE.txt), [NLayer](src/SoloUI/Audio/Licenses/NLayer.txt), [NVorbis](src/SoloUI/Audio/Licenses/NVorbis.txt) and [ConPTY](apps/SoloUI.Terminal/Microsoft.Windows.Console.ConPTY.LICENSE.txt). The SoloUI NuGet package includes component notices under `licenses/`.
