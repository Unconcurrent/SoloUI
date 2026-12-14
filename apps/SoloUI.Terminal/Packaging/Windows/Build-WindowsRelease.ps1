#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OpenConsoleSource,
    [Parameter(Mandatory)][string]$MSBuild,
    [Parameter(Mandatory)][string]$NuGet,
    [Parameter(Mandatory)][string]$WindowsSdkBin,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$PickerCertificateThumbprint,
    [string]$NativeAotCompilerVersion = '10.0.15',
    [string]$PowerShellReadLinePackage
)

$ErrorActionPreference = 'Stop'
function Run-Tool($file, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    & $file @arguments 2>&1 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$file exited $LASTEXITCODE." }
}

$consoleTag = 'v1.25.3131.0'
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../SoloUI.Terminal.csproj')).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Choose a new output directory: $output" }
$source = (Resolve-Path -LiteralPath $OpenConsoleSource).Path
if (!(git -C $source tag --list $consoleTag)) { throw "Fetch OpenConsole $consoleTag before building the release." }
$certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$PickerCertificateThumbprint"
if (!$certificate.HasPrivateKey -or $certificate.Subject -ne 'CN=Sologub Terminal Picker') {
    throw 'Use the local Sologub Terminal Picker certificate.'
}

$work = New-Item -ItemType Directory -Path $output
$console = Join-Path $work.FullName 'console-source'
$archive = Join-Path $work.FullName 'archive'
$payload = Join-Path $archive 'payload'
$rid = 'win-x64'
$managed = Join-Path $payload 'managed'
$framework = Join-Path $payload "framework-dependent/$rid"
$native = Join-Path $payload "native-aot/$rid"
$common = Join-Path $payload "common/$rid"
$launchers = Join-Path $payload "launcher/$rid"
$portable = Join-Path $work.FullName 'managed-build'
$aot = Join-Path $work.FullName 'native-aot-build'
$manifest = Join-Path $work.FullName 'picker'
Run-Tool git @('-C', $source, 'worktree', 'add', '--detach', $console, $consoleTag)
Run-Tool git @('-C', $console, 'apply', '--unidiff-zero', (Join-Path $PSScriptRoot 'OpenConsole.patch'))
Push-Location $console
try {
    Run-Tool $NuGet @('restore', 'dep/nuget/packages.config', '-PackagesDirectory', 'packages', '-NonInteractive')
    Run-Tool $MSBuild @('src/host/exe/Host.EXE.vcxproj', '/p:Configuration=Release', '/p:Platform=x64',
        '/p:WindowsTerminalBranding=Dev', "/p:SolutionDir=$console/", '/m:4', '/v:minimal')
} finally { Pop-Location }
Run-Tool dotnet @('publish', $project, '-c', 'Release', '--self-contained', 'false', '-p:UseAppHost=false',
    '-p:RollForward=LatestMajor', '-warnaserror', '-o', $portable)
Run-Tool dotnet @('publish', $project, '-c', 'Release', '-r', $rid, '-p:SoloTermNativeAot=true',
    "-p:SoloTermILCompilerVersion=$NativeAotCompilerVersion", '-warnaserror', '-o', $aot)
New-Item -ItemType Directory -Path $managed,$framework,$native,$common,$launchers,(Join-Path $common 'conpty') -Force | Out-Null
Get-ChildItem -LiteralPath $portable -File | Where-Object Extension -in '.dll','.json' | Copy-Item -Destination $managed
Copy-Item -LiteralPath (Join-Path $portable 'extensions') -Destination $common -Recurse
$quickJs = Join-Path $portable 'native/win-x64/qjs.dll'
$quickJsRuntime = New-Item -ItemType Directory -Path (Join-Path $framework 'native/win-x64') -Force
Copy-Item -LiteralPath $quickJs -Destination $quickJsRuntime.FullName
Copy-Item -LiteralPath (Join-Path $portable 'conpty/x64') -Destination (Join-Path $common 'conpty') -Recurse
Copy-Item -LiteralPath (Join-Path $portable 'Microsoft.Windows.Console.ConPTY.LICENSE.txt'),
    (Join-Path $portable 'soloterm.ico') -Destination $common
if (!$PowerShellReadLinePackage) {
    $PowerShellReadLinePackage = Join-Path $work.FullName 'PSReadLine.2.4.5.nupkg'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://www.powershellgallery.com/api/v2/package/PSReadLine/2.4.5' -OutFile $PowerShellReadLinePackage
}
& (Join-Path $PSScriptRoot 'Add-PSReadLine.ps1') -Package $PowerShellReadLinePackage -Destination $common
Copy-Item -LiteralPath (Join-Path $aot 'SoloUI.Terminal.exe') -Destination $native
$runtimeNotices = Join-Path $aot 'dotnet-runtime-notices'
if (Test-Path -LiteralPath $runtimeNotices -PathType Container) {
    Copy-Item -LiteralPath $runtimeNotices -Destination $native -Recurse
}
$commonLicenses = New-Item -ItemType Directory -Path (Join-Path $common 'licenses')
Get-ChildItem -LiteralPath (Join-Path $portable 'licenses') | Where-Object Name -cne 'Wayland' |
    Copy-Item -Destination $commonLicenses.FullName -Recurse
# The installer rejects duplicate top-level layer entries, including licenses directories.
$waylandNotice = Join-Path $portable 'licenses/Wayland/PROTOCOL-NOTICES.txt'
Copy-Item -LiteralPath $waylandNotice -Destination (Join-Path $managed 'Wayland.PROTOCOL-NOTICES.txt')
Copy-Item -LiteralPath (Join-Path $console 'bin/x64/Release/OpenConsole.exe') -Destination (Join-Path $common 'Console.exe')
Copy-Item -LiteralPath (Join-Path $console 'bin/x64/Release/OpenConsoleProxy.dll') -Destination (Join-Path $common 'HandoffProxy.dll')
Copy-Item -LiteralPath (Join-Path $console 'LICENSE') -Destination (Join-Path $common 'OpenConsole.LICENSE.txt')

$managedVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $managed 'SoloUI.Terminal.dll'))
$exe = Join-Path $native 'SoloUI.Terminal.exe'
$version = ([version][Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion).ToString()
if ($version -ne $managedVersion.FileVersion) { throw 'The native and managed release versions differ.' }
$resource = Join-Path $work.FullName 'FrameworkHost.rc'
$versionFields = $version.Replace('.', ',')
$resourceIcon = (Join-Path $common 'soloterm.ico').Replace('\', '\\')
@"
#include <windows.h>
32512 ICON "$resourceIcon"
VS_VERSION_INFO VERSIONINFO
FILEVERSION $versionFields
PRODUCTVERSION $versionFields
FILEOS VOS_NT_WINDOWS32
FILETYPE VFT_APP
BEGIN
  BLOCK "StringFileInfo"
  BEGIN
    BLOCK "040904b0"
    BEGIN
      VALUE "FileDescription", "SoloTerm\0"
      VALUE "FileVersion", "$version\0"
      VALUE "ProductName", "SoloTerm\0"
      VALUE "ProductVersion", "$($managedVersion.ProductVersion)\0"
    END
  END
  BLOCK "VarFileInfo"
  BEGIN
    VALUE "Translation", 0x409, 1200
  END
END
"@ | Set-Content -LiteralPath $resource -Encoding Ascii
$dotnet = Split-Path (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source -Parent
$hostPack = Get-ChildItem -LiteralPath (Join-Path $dotnet "packs/Microsoft.NETCore.App.Host.$rid") -Directory |
    Where-Object { $_.Name -match '^10\.\d+\.\d+$' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$hostPack) { throw 'The .NET 10 SDK Windows x64 host pack is required.' }
$hostNative = Join-Path $hostPack.FullName "runtimes/$rid/native"
$hostProject = Join-Path $PSScriptRoot 'FrameworkHost.vcxproj'
$hostObject = Join-Path $work.FullName 'framework-host-obj/'
$hostBin = Join-Path $work.FullName 'framework-host-bin/'
$nativeBuild = @($hostProject, '/p:Configuration=Release', '/p:Platform=x64', "/p:IntDir=$hostObject", '/v:minimal')
Run-Tool $MSBuild ($nativeBuild + @("/p:DotNetHostNativeDirectory=$hostNative", "/p:VersionResource=$resource", "/p:OutDir=$hostBin",
    '/p:TargetName=SoloUI.Terminal'))
Copy-Item -LiteralPath (Join-Path $hostBin 'SoloUI.Terminal.exe') -Destination $framework
foreach ($directory in $framework, $native) {
    $gui = Join-Path $directory 'SoloUI.Terminal.exe'
    $command = Join-Path $directory 'soloterm.exe'
    Run-Tool $MSBuild ($nativeBuild + @('/t:MakeConsoleLauncher', "/p:GuiLauncher=$gui", "/p:ConsoleLauncher=$command"))
}
$stableResource = Join-Path $work.FullName 'StableLauncher.rc'
@"
#include <windows.h>
32512 ICON "$resourceIcon"
STRINGTABLE
BEGIN
  101 "SoloTerm"
END
"@ | Set-Content -LiteralPath $stableResource -Encoding Ascii
$stableObject = Join-Path $work.FullName 'stable-launcher-obj/'
$stableDirectory = $launchers.TrimEnd('/') + '/'
Run-Tool $MSBuild @($hostProject, '/p:Configuration=Release', '/p:Platform=x64', '/p:BuildStableLauncher=true',
    "/p:IntDir=$stableObject", "/p:OutDir=$stableDirectory", "/p:VersionResource=$stableResource",
    '/p:TargetName=SoloUI.Terminal', '/v:minimal')
Run-Tool $MSBuild ($nativeBuild + @('/t:MakeConsoleLauncher',
    "/p:GuiLauncher=$(Join-Path $launchers 'SoloUI.Terminal.exe')", "/p:ConsoleLauncher=$(Join-Path $launchers 'soloterm.exe')"))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-Windows.ps1'),(Join-Path $PSScriptRoot 'Uninstall-Windows.ps1') -Destination $archive

$assets = New-Item -ItemType Directory -Path (Join-Path $manifest 'Assets') -Force
$public = New-Item -ItemType Directory -Path (Join-Path $manifest 'Public')
Set-Content -LiteralPath (Join-Path $public.FullName 'README.txt') -Value "Sologub's Terminal picker metadata."
Add-Type -AssemblyName System.Drawing
# The original ICO contains a PNG-backed 256-pixel image. Decode that entry directly on Windows PowerShell.
$ico = [IO.File]::ReadAllBytes((Join-Path $common 'soloterm.ico'))
$count = [BitConverter]::ToUInt16($ico, 4)
$entry = 0
for ($index = 0; $index -lt $count; $index++) {
    $offset = 6 + 16 * $index
    if ($ico[$offset] -eq 0 -and $ico[$offset + 1] -eq 0) { $entry = $offset; break }
}
if (!$entry) { throw 'soloterm.ico is missing its 256-pixel art.' }
$length = [BitConverter]::ToInt32($ico, $entry + 8)
$start = [BitConverter]::ToInt32($ico, $entry + 12)
$image = [IO.MemoryStream]::new($ico, $start, $length)
try {
    $bitmap = [Drawing.Bitmap]::new($image)
    try {
        foreach ($size in 44,50,150) {
            $logo = [Drawing.Bitmap]::new($bitmap, $size, $size)
            try { $logo.Save((Join-Path $assets.FullName "Logo$size.png"), [Drawing.Imaging.ImageFormat]::Png) }
            finally { $logo.Dispose() }
        }
    } finally { $bitmap.Dispose() }
} finally { $image.Dispose() }
Copy-Item -LiteralPath $assets.FullName,$public.FullName -Destination $common -Recurse

$xml = [xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Picker.AppxManifest.xml') -Raw)
$xml.Package.Identity.Version = $version
$xml.Save((Join-Path $manifest 'AppxManifest.xml'))
$picker = Join-Path $common 'SoloTerm-Picker.msix'
Run-Tool (Join-Path $WindowsSdkBin 'MakeAppx.exe') @('pack', '/nv', '/d', $manifest, '/p', $picker)
Run-Tool (Join-Path $WindowsSdkBin 'SignTool.exe') @('sign', '/fd', 'SHA256', '/sha1', $certificate.Thumbprint, '/s', 'My', $picker)
Export-Certificate -Cert $certificate -FilePath (Join-Path $common 'SoloTerm-Picker.cer') | Out-Null
$firstParty = @((Join-Path $common 'Console.exe'), (Join-Path $common 'HandoffProxy.dll'))
$firstParty += Get-ChildItem -LiteralPath $managed -File | Where-Object { $_.Name -like 'SoloUI*.dll' -or
    $_.Name -like 'QuickJS.Aot*.dll' } | Select-Object -ExpandProperty FullName
foreach ($directory in $framework, $native, $launchers) {
    $firstParty += Join-Path $directory 'SoloUI.Terminal.exe'
    $firstParty += Join-Path $directory 'soloterm.exe'
}
$signRelease = Join-Path $PSScriptRoot 'Sign-WindowsReleaseFiles.ps1'
$relative = @($firstParty | ForEach-Object { $_.Substring($archive.Length + 1).Replace('\', '/') })
@{ Version = $version; Files = $relative } | ConvertTo-Json | Set-Content -LiteralPath (
    Join-Path $work.FullName 'windows-release.json') -Encoding UTF8
& $signRelease -Path $firstParty -RootDirectory $archive -RequestArchive (Join-Path $work.FullName 'windows-signing-request.zip')
Write-Host 'Transfer the signing request to the authorized signing custodian. Complete-WindowsRelease.ps1 consumes the returned signed layout.'
