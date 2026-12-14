#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [Parameter(Mandatory)][string]$SignedFilesDirectory,
    [Parameter(Mandatory)][string]$WindowsSdkBin,
    [string]$InnoSetupCompiler
)
$ErrorActionPreference = 'Stop'
$work = (Get-Item -LiteralPath $ReleaseDirectory).FullName
$archive = Join-Path $work 'archive'
$state = Get-Content -LiteralPath (Join-Path $work 'windows-release.json') -Raw | ConvertFrom-Json
$files = @($state.Files | ForEach-Object { Join-Path $archive $_ })
$zip = Join-Path $work 'soloterm-win-x64.zip'
if (Test-Path -LiteralPath $zip) { throw "Release media already exists at $zip." }
& (Join-Path $PSScriptRoot 'Sign-WindowsReleaseFiles.ps1') -Path $files -RootDirectory $archive `
    -SignedDirectory $SignedFilesDirectory -WindowsSdkBin $WindowsSdkBin
Compress-Archive -Path (Join-Path $archive '*') -DestinationPath $zip
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-Windows.ps1') -Destination $work
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall-Windows.ps1') -Destination $work
if ($InnoSetupCompiler) {
    & (Join-Path $PSScriptRoot 'Build-WindowsSetup.ps1') -InnoSetupCompiler $InnoSetupCompiler `
        -ReleaseMedia $zip -ReleaseVersion $state.Version -OutputDirectory $work
}
