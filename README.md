# SoloUI

SoloUI is a retained UI library for .NET 10 and later. Build windows and controls with C# objects, properties and events. SoloUI handles layout and CPU rendering. The platform provides window presentation, input and desktop services.

The desktop backends are Win32, AppKit, Wayland and X11, including XWayland. The production browser backend mounts SoloUI windows inside a page using .NET WebAssembly. See the [package guide](src/SoloUI/Package/README.md) for runtime and native library requirements.

## Build and run

Use the .NET 10 SDK or later for the library and desktop solution. Run these commands from the repository root. Building or running SoloTerm on Linux or macOS also requires a C compiler and the system headers for its PTY helper.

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

The [browser package consumer](apps/SoloUI.BrowserConsumer/README.md) runs the same Order editor as the desktop sample. Use the .NET 11 SDK, install its `wasm-tools` workload and publish the consumer against the local package feed. Keep the entire AppBundle together, including `_framework` and `soloui-browser.js`. The [website project](apps/SoloUI.Website/README.md) is a separate source-built example with a Designer playground.

The website and browser sample use Mono WebAssembly on .NET 11. A normal publish uses Release with SIMD and ahead-of-time compilation. For a new browser project with `Microsoft.NET.Sdk.WebAssembly`, use the .NET 11 SDK with its `wasm-tools` workload and these properties.

```xml
<PropertyGroup>
  <TargetFramework>net11.0</TargetFramework>
  <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
  <RuntimeFlavor>Mono</RuntimeFlavor>
  <PublishRelease>true</PublishRelease>
  <WasmEnableSIMD>true</WasmEnableSIMD>
  <RunAOTCompilation Condition="'$(Configuration)' == 'Release'">true</RunAOTCompilation>
</PropertyGroup>
```

Use `-p:RunAOTCompilation=false` for a faster development publish with a smaller download. On one Windows desktop, the website loaded 29.2 MB of uncompressed runtime resources interpreted and 56.2 MB compiled. With the interpreter, the median full repaint across 24 documentation examples rose from 0.5 to 2.7 ms in Chrome and from 1 to 4.5 ms in Firefox. The median full Inspector repaint rose from 1.6 to 6.2 ms in Chrome and from 2 to 8 ms in Firefox. These are local measurements with the same CPU renderer, trimming and SIMD settings. Network transfer, device speed and browser versions affect the trade-off.

### Browser globalization

Keep the default ICU configuration when application code uses localized dates, numeric formats, casing or collation. The browser host prepares the current culture's number, date and comparison data while loading. This moves work to startup. Application code that calls `ToString` or uses interpolation still pays for the runtime formatter. [SoloFormat](docs/controls/editing.md#formatting-a-value-for-display) supports numeric spans, field parsing, percentages and playback times.

The table measures the `SoloUI.applicationCulture` interval in milliseconds, separately from the download. Each cell is one fresh en-US profile on the same Windows desktop with .NET 11.0.100 Release AOT and SIMD. Chrome used CPU throttling at 4× and 6×. Runtime bytes are HTTP response bodies under `/runtime/` through the first workbench frame on an uncompressed loopback server. ICU bytes are included. Compression, cache state and locale selection change these figures.

| .NET 11 configuration | Runtime bytes | ICU bytes | Chrome 1× | Chrome 4× | Chrome 6× | Firefox 1× |
|---|---:|---:|---:|---:|---:|---:|
| Default ICU | 58,026,511 | 621,712 | 28.7 | 154.9 | 248.7 | 11.0 |
| Hybrid flag | 58,026,557 | 621,712 | 28.3 | 146.5 | 246.1 | 11.0 |
| Invariant | 55,745,260 | 0 | 0.8 | 5.0 | 7.7 | 0.0 |

`HybridGlobalization=true` added a configuration entry. The browser downloaded the identical native module and ICU file. The [.NET 11 runtime](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Globalization/GlobalizationMode.cs) implements hybrid mode for Apple mobile targets. This flag offers no browser size benefit.

`InvariantGlobalization=true` saved 2,281,251 bytes in this comparison by dropping ICU and trimming runtime code. It removes culture-specific .NET number and date conventions, linguistic sorting and locale-sensitive casing. Named cultures fail by default. Allowing their creation does not restore their data. Browser-provided formatting in a control cannot restore these semantics in application code. See [.NET globalization settings](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/globalization). The website uses the default ICU configuration.

## SoloTerm

SoloTerm is the terminal application built on SoloUI's reusable [TerminalControl](docs/controls/terminal-control.md). Run it from a graphical desktop with:

```sh
dotnet run --project apps/SoloUI.Terminal/SoloUI.Terminal.csproj -c Release
```

The [terminal guide](docs/terminal.md) covers the app and shortcuts. The [installer guide](apps/SoloUI.Terminal/Packaging/README.md) describes the Windows release builder, Linux signed updates and macOS packaging, including each platform's tools and the paired framework-dependent and NativeAOT payloads.

## Licenses and notices

SoloUI and the first-party apps, samples and tools in its source distribution are [MIT licensed](LICENSE) by Sologub. This includes SoloTerm and its [QuickJS.Aot bindings](vendor/QuickJS.Aot/README.md). See the [distribution inventory](docs/source-distribution.md).

The [music notice](apps/SoloUI.Website/Site/audio/NOTICE.md) covers the separate licence for the website audio example.

The [Wayland protocol definitions](tools/wayland/protocols) include their upstream notices. See also the notices for [OneFont and Unicode](src/SoloUI.OneFont/THIRD-PARTY-NOTICES.md), [StbImageSharp](src/SoloUI.StbImageSharp/LICENSE-MIT.txt), [bundled fonts](src/SoloUI/Text/Fonts/UPSTREAM.txt), [Lucide and Feather](src/SoloUI/Drawing/LucideAssets/LICENSE.txt), [NLayer](src/SoloUI/Audio/Licenses/NLayer.txt), [SharpJaad.AAC](src/SoloUI/Audio/Licenses/SharpJaad.AAC.txt), [NVorbis](src/SoloUI/Audio/Licenses/NVorbis.txt) and [ConPTY](apps/SoloUI.Terminal/Microsoft.Windows.Console.ConPTY.LICENSE.txt). The SoloUI NuGet package includes component notices under `licenses/`.
