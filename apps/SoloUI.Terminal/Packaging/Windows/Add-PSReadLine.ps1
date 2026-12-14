#Requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Destination
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$module = Join-Path $Destination 'shell-integration/powershell/Modules/PSReadLine/2.4.5'
$null = New-Item -ItemType Directory -Path $module -Force
$inputFiles = @(
    'PSReadLine.psd1', 'PSReadLine.psm1', 'PSReadLine.format.ps1xml', 'License.txt',
    'Microsoft.PowerShell.PSReadLine.dll', 'Microsoft.PowerShell.Pager.dll',
    'net6plus/Microsoft.PowerShell.PSReadLine.Polyfiller.dll',
    'netstd/Microsoft.PowerShell.PSReadLine.Polyfiller.dll'
)
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).ProviderPath)
try {
    foreach ($name in $inputFiles) {
        $entries = @($archive.Entries | Where-Object FullName -CEQ $name)
        if ($entries.Count -ne 1) { throw "Invalid PSReadLine package entry: $name" }
        $output = Join-Path $module $name
        $null = New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $output)
    }
} finally { $archive.Dispose() }
$manifest = Import-PowerShellDataFile -LiteralPath (Join-Path $module 'PSReadLine.psd1')
if ([version]$manifest.ModuleVersion -ne [version]'2.4.5' -or [version]$manifest.PowerShellVersion -ne [version]'5.1') {
    throw 'The PSReadLine version or compatibility requirements differ.'
}
foreach ($name in $inputFiles | Where-Object { $_ -ne 'License.txt' }) {
    $signature = Get-AuthenticodeSignature -LiteralPath (Join-Path $module $name)
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
        throw "Microsoft signature verification failed for $name."
    }
}
