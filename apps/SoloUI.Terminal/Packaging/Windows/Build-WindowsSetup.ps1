#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$InnoSetupCompiler,
    [string]$ReleaseMedia,
    [string]$ReleaseVersion,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$SignedFilesDirectory,
    [string]$WindowsSdkBin
)

$ErrorActionPreference = 'Stop'
$output = (Get-Item -LiteralPath $OutputDirectory).FullName
$final = Join-Path $output 'SoloTerm-Setup-x64.exe'
if (Test-Path -LiteralPath $final) { throw "Setup already exists at $final." }

$unsigned = Join-Path $output 'setup-unsigned'
$staged = Join-Path $unsigned 'SoloTerm-Setup-x64.exe'
if ($SignedFilesDirectory) {
    if (!$WindowsSdkBin) { throw 'WindowsSdkBin is required to verify the signed Setup.' }
    & (Join-Path $PSScriptRoot 'Sign-WindowsReleaseFiles.ps1') -Path $staged -RootDirectory $unsigned `
        -SignedDirectory $SignedFilesDirectory -WindowsSdkBin $WindowsSdkBin
    Copy-Item -LiteralPath $staged -Destination $final
    Write-Host "Verified Setup is ready at $final."
    return
}
if (!$InnoSetupCompiler -or !$ReleaseMedia -or !$ReleaseVersion) {
    throw 'Building unsigned Setup requires InnoSetupCompiler, ReleaseMedia and ReleaseVersion.'
}
if (Test-Path -LiteralPath $unsigned) { throw "Unsigned Setup directory already exists at $unsigned." }
$media = (Get-Item -LiteralPath $ReleaseMedia).FullName
New-Item -ItemType Directory -Path $unsigned | Out-Null
& $InnoSetupCompiler "/DReleaseMedia=$media" "/DReleaseVersion=$ReleaseVersion" "/O$unsigned" '/FSoloTerm-Setup-x64' (
    Join-Path $PSScriptRoot 'Setup-Windows.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup exited $LASTEXITCODE." }
Write-Host "Send unsigned Setup for signing: $staged"
Write-Host "SHA-256: $((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash)"
