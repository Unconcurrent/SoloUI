#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName = 'Prepare')]
param(
    [Parameter(Mandatory)][string[]]$Path,
    [Parameter(Mandatory)][string]$RootDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Prepare')][string]$RequestArchive,
    [Parameter(Mandatory, ParameterSetName = 'Import')][string]$SignedDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Import')][string]$WindowsSdkBin
)
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $RootDirectory).FullName.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
$inputs = @(foreach ($file in $Path) {
    $item = Get-Item -LiteralPath $file
    if (!$item.FullName.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) -or
        $item.Extension -notin '.exe', '.dll') {
        throw "Signing input is not an EXE or DLL under $($root): $file"
    }
    [pscustomobject]@{ File = $item.FullName; Relative = $item.FullName.Substring($root.Length) }
})
if (!$inputs.Count) { throw 'No signing inputs were supplied.' }
if ($PSCmdlet.ParameterSetName -eq 'Prepare') {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open([IO.Path]::GetFullPath($RequestArchive), [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($inputFile in $inputs) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $inputFile.File,
                $inputFile.Relative.Replace('\', '/'), [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $zip.Dispose() }
    Write-Host "Signing request: $RequestArchive"
    Write-Host "SHA-256: $((Get-FileHash -LiteralPath $RequestArchive -Algorithm SHA256).Hash)"
    return
}
function Get-UnsignedImage([string]$file) {
    # Authenticode changes the checksum, certificate directory and trailing certificate only.
    $bytes = [IO.File]::ReadAllBytes($file)
    if ($bytes.Length -lt 64 -or [BitConverter]::ToUInt16($bytes, 0) -ne 0x5a4d) {
        throw [FormatException]::new("Not a PE image: $file")
    }
    $pe = [BitConverter]::ToInt32($bytes, 60)
    if ($pe -lt 64 -or $pe -gt $bytes.Length - 176 -or [BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550) {
        throw [FormatException]::new("Invalid PE header: $file")
    }
    $optional = $pe + 24
    $magic = [BitConverter]::ToUInt16($bytes, $optional)
    $directory = switch ($magic) {
        0x10b { $optional + 128 }
        0x20b { $optional + 144 }
        default { throw [FormatException]::new("Invalid PE format: $file") }
    }
    $certificate = [BitConverter]::ToUInt32($bytes, $directory)
    $length = [BitConverter]::ToUInt32($bytes, $directory + 4)
    if (($certificate -eq 0) -ne ($length -eq 0) -or
        ($length -gt 0 -and ($certificate -lt $directory + 8 -or [long]$certificate + $length -ne $bytes.Length))) {
        throw [FormatException]::new("Unsupported PE certificate layout: $file")
    }
    [Array]::Clear($bytes, $optional + 64, 4)
    [Array]::Clear($bytes, $directory, 8)
    if ($length) {
        $image = [byte[]]::new($certificate)
        [Array]::Copy($bytes, $image, $certificate)
        $bytes = $image
    }
    return ,$bytes
}
$signTool = (Get-Item -LiteralPath (Join-Path $WindowsSdkBin 'SignTool.exe')).FullName
$signedRoot = (Get-Item -LiteralPath $SignedDirectory).FullName
$verified = @(foreach ($inputFile in $inputs) {
    $returned = (Get-Item -LiteralPath (Join-Path $signedRoot $inputFile.Relative)).FullName
    $signature = Get-AuthenticodeSignature -LiteralPath $returned
    if ($signature.SignatureType -ne 'Authenticode' -or $signature.Status -ne 'Valid' -or
        !$signature.SignerCertificate -or !$signature.TimeStamperCertificate) {
        throw "Windows could not verify the timestamped Authenticode signature for $returned."
    }
    $publisher = $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    if ($publisher -cne 'SeriousBit Srl') { throw "Unexpected verified publisher for $returned." }
    & $signTool verify /pa /all /tw $returned | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Signature verification failed for $returned." }
    $original = Get-UnsignedImage $inputFile.File
    $signed = Get-UnsignedImage $returned
    $common = [Math]::Min($original.Length, $signed.Length)
    $hasher = [Security.Cryptography.SHA256]::Create()
    try {
        $originalHash = [BitConverter]::ToString($hasher.ComputeHash($original, 0, $common))
        $signedHash = [BitConverter]::ToString($hasher.ComputeHash($signed, 0, $common))
    } finally { $hasher.Dispose() }
    if ($originalHash -cne $signedHash) { throw "Signing changed the PE image: $returned" }
    $longer = $signed
    if ($original.Length -gt $signed.Length) { $longer = $original }
    if ($longer.Length - $common -gt 7) { throw "Signing changed the PE image length: $returned" }
    for ($index = $common; $index -lt $longer.Length; $index++) {
        if ($longer[$index] -ne 0) { throw "Signing changed the PE image suffix: $returned" }
    }
    [pscustomobject]@{ Source = $returned; Destination = $inputFile.File }
})
# Verify the complete response before replacing any producer input.
foreach ($file in $verified) {
    Copy-Item -LiteralPath $file.Source -Destination $file.Destination -Force
    Write-Host "Verified signed image: $($file.Destination)"
}
