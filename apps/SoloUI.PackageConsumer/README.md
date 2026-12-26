# SoloUI package consumer

This sample builds against the NuGet package and exercises its implicit imports, bundled fonts, Lucide artwork, PNG and JPEG decoders, and a shared editor document. It opens an ordinary native window and closes it after painting. Run it on a Windows x64 desktop for Windows verification.

From the SoloUI repository root, create a local feed and copy the sample outside the repository. This keeps the sample independent of the repository's build imports and project references.

```powershell
$workspace = Join-Path $env:TEMP ('soloui-package-' + [Guid]::NewGuid().ToString('N'))
$feed = Join-Path $workspace 'feed'
$consumer = Join-Path $workspace 'consumer'
$version = '1.0.0-local.1'
New-Item -ItemType Directory -Path $workspace | Out-Null
dotnet pack src/SoloUI/SoloUI.csproj -c Release "-p:PackageVersion=$version" -o $feed
Copy-Item apps/SoloUI.PackageConsumer $consumer -Recurse
Set-Location $consumer
```

Save this as `NuGet.Config` beside the copied project. The mapping restricts SoloUI to the local feed and allows the SDK to restore its publishing tools.

```xml
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="../feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="SoloUI" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
```

Run the framework-dependent build and the two Windows x64 publishes. NativeAOT requires the .NET SDK and the Windows C++ build tools.

```powershell
$package = "-p:SoloUIPackageVersion=$version"
dotnet run $package
dotnet publish -c Release -r win-x64 --self-contained true $package -p:PublishTrimmed=true -o ../trimmed
& ../trimmed/SoloUI.PackageConsumer.exe
dotnet publish -c Release -r win-x64 --self-contained true $package -p:PublishAot=true -o ../aot
& ../aot/SoloUI.PackageConsumer.exe
```

## Ordinary records

Run `dotnet run $package -- --records`. Click **ID** to sort the two users by their numeric IDs, then click **Replace users** to show the new collection in that order.

## Order editor

Run `dotnet run $package -- --edit` for the same order editor used by
the browser consumer. Edit the order name and multiline notes, open the
preview dialog, or switch between the draft and the orders table using
the application's Back and Forward buttons.

The editor action row is a custom Panel layout. Its MeasureCore and
ArrangeCore use FitToPixels to fit the bounded width offer to whole surface
pixels, including window zoom. Both phases use the same fitted offer, so the
row does not grow by a pixel beyond its parent's space. Content based desired
sizes should keep the framework's round up behavior so they remain fully
visible.

For the public in-memory inspector console, build with `-p:SoloUIInspectorConsumer=true` and run the executable with
optional viewport arguments `390 844` or `1280 800`. It accepts one structured request per standard-input line and
returns one JSON reply. See the [inspector guide](../../docs/inspection.md) for discovery, input, capture, edits and waits.
