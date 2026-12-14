#Requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][string]$ResultFile
)

$ErrorActionPreference = 'Stop'
$directory = Join-Path (Split-Path -Parent $ResultFile) ('release-' + [guid]::NewGuid().ToString('N'))
[IO.File]::Delete($ResultFile)
try {
    # Use the stock .NET Framework API, independent of installed Archive modules.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($Archive, $directory)
    & (Join-Path $directory 'Install-Windows.ps1') -Operation Install -PublishDirectory (Join-Path $directory 'payload') `
        -WarningVariable installWarnings
} catch {
    $result = @($_.Exception.Message; foreach ($notice in $installWarnings) { [string]$notice })
    [IO.File]::WriteAllLines($ResultFile, [string[]]$result, [Text.Encoding]::UTF8)
    exit 1
}
if ($installWarnings) {
    try { [IO.File]::WriteAllLines($ResultFile, [string[]]$installWarnings, [Text.Encoding]::UTF8) }
    catch { Write-Warning $_.Exception.Message }
}
