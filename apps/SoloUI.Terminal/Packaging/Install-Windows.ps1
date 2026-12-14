#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$PublishDirectory = (Join-Path $PSScriptRoot 'payload'),
    [string]$StageRoot
)

$ErrorActionPreference = 'Stop'
$publish = (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath
foreach ($file in 'SoloUI.Terminal.exe', 'SoloUI.Terminal.dll', 'coreclr.dll', 'soloterm.ico') {
    if (!(Test-Path -LiteralPath (Join-Path $publish $file) -PathType Leaf)) {
        throw "The Windows self-contained publish is missing $file."
    }
}

if ($StageRoot) {
    $root = [IO.Path]::GetFullPath($StageRoot)
    $programs = Join-Path $root 'Programs'
    $shortcuts = Join-Path $root 'Start Menu'
} else {
    $programs = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs'
    $shortcuts = [Environment]::GetFolderPath('Programs')
}
$root = Join-Path $programs 'Sologub''s Terminal'
$releases = Join-Path $root 'releases'
$shortcutPath = Join-Path $shortcuts 'Sologub''s Terminal.lnk'
if ([IO.Directory]::Exists($root) -and
    ![IO.Directory]::Exists($releases) -and
    ![IO.File]::Exists((Join-Path $root 'soloterm.exe'))) {
    throw "The install destination already contains another application: $root"
}

[IO.Directory]::CreateDirectory($releases) | Out-Null
[IO.Directory]::CreateDirectory($shortcuts) | Out-Null
$guard = [IO.File]::Open((Join-Path $root '.install.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$id = [Guid]::NewGuid().ToString('N')
$target = Join-Path $releases $id
$nextShortcut = Join-Path $shortcuts ('.soloterm-' + $id + '.lnk')
$complete = $false

try {
    $shell = New-Object -ComObject WScript.Shell
    $previous = $null
    if ([IO.File]::Exists($shortcutPath)) {
        $former = $shell.CreateShortcut($shortcutPath).TargetPath
        $previous = [IO.Path]::GetDirectoryName($former)
        if (!$previous -or ($previous -ne $root -and [IO.Path]::GetDirectoryName($previous) -ne $releases) -or
            [IO.Path]::GetFileName($former) -notin 'soloterm.exe', 'SoloUI.Terminal.exe') {
            throw "The Start Menu entry already belongs to another application: $shortcutPath"
        }
        $probe = [IO.File]::Open((Join-Path $previous 'SoloUI.Terminal.dll'), 'Open', 'Read', 'None')
        $probe.Dispose()
    }
    [IO.Directory]::CreateDirectory($target) | Out-Null
    $pairedHosts = [IO.File]::Exists((Join-Path $publish 'soloterm.exe'))
    foreach ($item in Get-ChildItem -LiteralPath $publish -Force) {
        $name = if (!$pairedHosts -and $item.Name -eq 'SoloUI.Terminal.exe') { 'soloterm.exe' } else { $item.Name }
        Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $target $name) -Recurse
    }
    $complete = $true
    $launcher = Join-Path $target 'soloterm.exe'
    $link = $shell.CreateShortcut($nextShortcut)
    $nativeEntry = if ($pairedHosts) { Join-Path $target 'SoloUI.Terminal.exe' } else { $launcher }
    $link.TargetPath = $nativeEntry
    $link.WorkingDirectory = [Environment]::GetFolderPath('UserProfile')
    $link.IconLocation = $nativeEntry + ',0'
    $link.Save()

    if (!$StageRoot) {
        $path = [Environment]::GetEnvironmentVariable('Path', 'User')
        $entries = @($path -split ';' | Where-Object {
            $_ -and $_ -ne $root -and !$_.StartsWith($releases + '\', [StringComparison]::OrdinalIgnoreCase)
        })
        [Environment]::SetEnvironmentVariable('Path', (($entries + $target) -join ';'), 'User')
    }

    # The old shortcut and any live shell's PATH still resolve a complete release until each reference switches.
    if ([IO.File]::Exists($shortcutPath)) {
        [IO.File]::Replace($nextShortcut, $shortcutPath, [NullString]::Value)
    } else { [IO.File]::Move($nextShortcut, $shortcutPath) }
    $launcher
} finally {
    try {
        if ([IO.File]::Exists($nextShortcut)) { [IO.File]::Delete($nextShortcut) }
        if (!$complete -and [IO.Directory]::Exists($target)) {
            $resolved = (Resolve-Path -LiteralPath $target).ProviderPath
            if ([IO.Path]::GetDirectoryName($resolved) -eq (Resolve-Path -LiteralPath $releases).ProviderPath -and
                [IO.Path]::GetFileName($resolved) -ceq $id) {
                [IO.Directory]::Delete($resolved, $true)
            }
        }
    } finally { $guard.Dispose() }
}
