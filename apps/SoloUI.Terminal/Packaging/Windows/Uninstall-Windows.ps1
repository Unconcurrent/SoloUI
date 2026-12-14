#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$machine = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
try {
    $key = $machine.OpenSubKey('Software\SoloUI\SoloTerm')
    if (!$key) { return }
    try { $installation = $key.GetValue('Installation') } finally { $key.Dispose() }
} finally { $machine.Dispose() }
if ($installation) { & (Join-Path $installation[0] 'Install-Windows.ps1') -Operation Uninstall }
