#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Install', 'Uninstall', 'RetireSuperseded', 'SelectDefault', 'RestoreDefault', 'PickerStatus', 'RegisterPicker', 'RefreshPicker', 'RemovePicker')]
    [string]$Operation = 'Install',
    [string]$PublishDirectory,
    [string]$ReleaseBaseUri = $env:SOLOTERM_RELEASE_BASE
)

$ErrorActionPreference = 'Stop'
if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'This SoloTerm installer requires x64 Windows. Use a package made for your Windows architecture.'
}
if (![Environment]::Is64BitProcess) {
    $native = Join-Path $env:SystemRoot 'Sysnative\WindowsPowerShell\v1.0\powershell.exe'
    $entry = $PSCommandPath
    $inline = !$entry
    if ($inline) {
        $entry = Join-Path ([IO.Path]::GetTempPath()) ('soloterm-entry-' + [guid]::NewGuid().ToString('N') + '.ps1')
        [IO.File]::WriteAllText($entry, $MyInvocation.MyCommand.Definition)
    }
    try {
        $parameters = @('-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $entry, '-Operation', $Operation)
        if ($PublishDirectory) { $parameters += @('-PublishDirectory', $PublishDirectory) }
        if ($ReleaseBaseUri) { $parameters += @('-ReleaseBaseUri', $ReleaseBaseUri) }
        & $native @parameters
        if ($LASTEXITCODE) { throw "Native SoloTerm setup returned exit code $LASTEXITCODE." }
    } finally {
        if ($inline) { [IO.File]::Delete($entry) }
    }
    return
}
$programFiles = [Environment]::GetFolderPath('ProgramFiles')
$installRoot = Join-Path $programFiles "Sologub's Terminal"
$releases = Join-Path $installRoot 'releases'
$startMenu = [Environment]::GetFolderPath('CommonPrograms')
$shortcut = Join-Path $startMenu "Sologub's Terminal.lnk"
$launcherNames = @('SoloUI.Terminal.exe', 'soloterm.exe')
$launchTarget = Join-Path $installRoot $launcherNames[0]
$stateKey = 'Software\SoloUI\SoloTerm'
$environmentKey = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
$chooserKey = 'Console\%%Startup'
$choices = [ordered]@{
    DelegationConsole = '{8F749337-7662-4477-9190-396EAD0F5045}'
    DelegationTerminal = '{04A53683-3EC1-40DD-932B-DD62BA10EB69}'
}
$servers = @('Console.exe', 'SoloUI.Terminal.exe')
$marker = '.soloterm-release'
$pickerName = 'SoloUI.SoloTerm.Picker'
$machine = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
$user = [Microsoft.Win32.Registry]::CurrentUser
$writes = [Collections.Generic.Stack[object]]::new()

function Refresh-ShellPath {
    if (!('SoloTermInstallation.EnvironmentBroadcast' -as [type])) {
        Add-Type -Namespace SoloTermInstallation -Name EnvironmentBroadcast -MemberDefinition @"
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern System.IntPtr SendMessageTimeout(System.IntPtr window, uint message,
    System.IntPtr parameter, string detail, uint flags, uint milliseconds, out System.IntPtr result);
"@
    }
    $ignored = [IntPtr]::Zero
    [void][SoloTermInstallation.EnvironmentBroadcast]::SendMessageTimeout([IntPtr]65535, 26, [IntPtr]::Zero,
        'Environment', 2, 150, [ref]$ignored)
}

function Read-RegistryValue($hive, $path, $name) {
    $key = $hive.OpenSubKey($path)
    if ($null -eq $key) { return $null }
    try {
        if ($name -in $key.GetValueNames()) {
            return [pscustomobject]@{
                Data = $key.GetValue($name, $null, 'DoNotExpandEnvironmentNames')
                Kind = $key.GetValueKind($name)
            }
        }
    } finally { $key.Dispose() }
}

function Write-RegistryValue($hive, $path, $name, $value) {
    if ($null -eq $value) {
        $key = $hive.OpenSubKey($path, $true)
        if ($key) {
            try { $key.DeleteValue($name, $false) } finally { $key.Dispose() }
        }
        return
    }
    $key = $hive.CreateSubKey($path)
    try { $key.SetValue($name, $value.Data, $value.Kind) } finally { $key.Dispose() }
}

function Set-InstallValue($hive, $path, $name, $data, $kind = 'String') {
    $previous = Read-RegistryValue $hive $path $name
    $next = if ($null -ne $data) { [pscustomobject]@{ Data = $data; Kind = $kind } }
    $writes.Push(@($hive, $path, $name, $previous))
    Write-RegistryValue $hive $path $name $next
}

function Undo-RegistryChanges {
    while ($writes.Count) {
        $entry = $writes.Pop()
        Write-RegistryValue $entry[0] $entry[1] $entry[2] $entry[3]
    }
}

function Get-ServerKey($id) { "Software\Classes\CLSID\$id\LocalServer32" }

function Test-OwnedRelease($directory) {
    if (!$directory -or ![IO.Path]::IsPathRooted($directory)) { return $false }
    $full = [IO.Path]::GetFullPath($directory)
    if ([IO.Path]::GetDirectoryName($full) -ine $releases -or [IO.Path]::GetFileName($full) -notmatch '^[0-9a-f]{32}$') {
        return $false
    }
    $info = Get-Item -LiteralPath $full -ErrorAction SilentlyContinue
    if (!$info -or ($info.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return $false }
    return Test-Path -LiteralPath (Join-Path $full $marker) -PathType Leaf
}

function Get-DefaultChoice {
    foreach ($name in $choices.Keys) {
        $current = Read-RegistryValue $user $chooserKey $name
        if ($null -eq $current) { '0' } else {
            if ($current.Kind -ne 'String') { throw "The Windows default terminal value $name is not a string." }
            '1' + $current.Data
        }
    }
}

function Test-SoloTermChoice($before) {
    $index = 0
    foreach ($id in $choices.Values) {
        if ($before[$index++] -ine ('1' + $id)) { return $false }
    }
    return $true
}

function Test-AvailableChoice($pair) {
    if (!$pair -or $pair.Kind -ne 'MultiString' -or $pair.Data.Length -ne 2) { return $false }
    $classes = @()
    foreach ($value in $pair.Data) {
        if ($value -eq '0') { $classes += [guid]::Empty; continue }
        $classId = [guid]::Empty
        if (!$value.StartsWith('1') -or ![guid]::TryParse($value.Substring(1), [ref]$classId)) { return $false }
        $classes += $classId
    }
    if ($classes -contains [guid]::Empty -or $classes -contains [guid]'{B23D10C0-E52E-411E-9D5B-C09FDF709C7D}') {
        return $true
    }
    if (Test-SoloTermChoice $pair.Data) { return $false }
    foreach ($pkg in Get-AppxPackage | Where-Object { $_.Status -eq 'Ok' }) {
        $manifest = Get-AppxPackageManifest -Package $pkg.PackageFullName -ErrorAction SilentlyContinue
        if (!$manifest) { continue }
        $extensions = $manifest.SelectNodes("//*[local-name()='AppExtension']")
        $console = $false
        $terminal = $false
        foreach ($extension in $extensions) {
            $node = $extension.SelectSingleNode("./*[local-name()='Properties']/*[local-name()='Clsid']")
            $classId = [guid]::Empty
            if (!$node -or ![guid]::TryParse($node.InnerText, [ref]$classId)) { continue }
            $name = $extension.GetAttribute('Name')
            if ($name -eq 'com.microsoft.windows.console.host' -and $classId -eq $classes[0]) { $console = $true }
            if ($name -eq 'com.microsoft.windows.terminal.host' -and $classId -eq $classes[1]) { $terminal = $true }
        }
        if ($console -and $terminal) { return $true }
    }
    return $false
}

function Set-DefaultChoice([bool]$select) {
    $before = @(Get-DefaultChoice)
    $currentIsSoloTerm = Test-SoloTermChoice $before
    if ($select) {
        foreach ($id in $choices.Values) {
            if (!(Read-RegistryValue $machine (Get-ServerKey $id) 'ServerExecutable')) {
                throw 'Install SoloTerm before making it the default terminal.'
            }
        }
        if ($currentIsSoloTerm) { return }
        Set-InstallValue $user $stateKey 'PreviousDefault' ([string[]]$before) 'MultiString'
        foreach ($name in $choices.Keys) { Set-InstallValue $user $chooserKey $name $choices[$name] }
    } else {
        $saved = Read-RegistryValue $user $stateKey 'PreviousDefault'
        if (!$saved) { return }
        if ($saved.Kind -ne 'MultiString' -or $saved.Data.Length -ne 2 -or
            @($saved.Data | Where-Object { $_ -notmatch '^(0|1.*)$' }).Count) {
            throw 'The recorded previous terminal selection is invalid.'
        }
        if ($currentIsSoloTerm) {
            $index = 0
            foreach ($name in $choices.Keys) {
                $value = $saved.Data[$index++]
                Set-InstallValue $user $chooserKey $name $(if ($value.StartsWith('1')) { $value.Substring(1) })
            }
        }
        Set-InstallValue $user $stateKey 'PreviousDefault' $null
    }
}

function Register-Picker($directory, [version]$release = $null) {
    $packagePath = Join-Path $directory 'SoloTerm-Picker.msix'
    $publicPath = Join-Path $directory 'SoloTerm-Picker.cer'
    $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new($publicPath)
    $trustedPath = 'Cert:\LocalMachine\TrustedPeople\' + $certificate.Thumbprint
    $imported = !(Test-Path -LiteralPath $trustedPath)
    if ($imported) {
        Import-Certificate -FilePath $publicPath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
    }

    try {
        $current = Get-AppxPackage -Name $pickerName
        if (!$current) {
            $before = @(Get-DefaultChoice)
            if (!(Test-SoloTermChoice $before)) {
                Set-InstallValue $user $stateKey 'PreviousDefault' ([string[]]$before) 'MultiString'
            }
        }
        # A repeated release can retain its existing metadata registration. The classic servers point to the active version.
        if (!$release) {
            $release = [version]([Diagnostics.FileVersionInfo]::GetVersionInfo(
                (Join-Path $directory 'SoloUI.Terminal.exe')).FileVersion)
        }
        if ($imported) { Set-InstallValue $machine $stateKey 'PickerTrust' $certificate.Thumbprint }
        if (!$current -or [version]$current.Version -lt $release) {
            Add-AppxPackage -Path $packagePath -ExternalLocation $directory -ErrorAction Stop
        }
    } catch {
        if ($imported) { Remove-Item -LiteralPath $trustedPath }
        throw
    }
}

function Read-ReleaseLine($directory) {
    $path = Join-Path $directory '.soloterm-line'
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        $line = [IO.File]::ReadAllText($path).Trim()
        if ($line -cin @('framework-dependent', 'self-contained')) { return $line }
        throw 'The installed SoloTerm payload line is invalid.'
    }
    $managed = Join-Path $directory 'SoloUI.Terminal.dll'
    if (!(Test-Path -LiteralPath $managed -PathType Leaf)) { return 'self-contained' }
    $config = Get-Content -LiteralPath (Join-Path $directory 'SoloUI.Terminal.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($config.runtimeOptions.includedFrameworks -and (Test-Path -LiteralPath (Join-Path $directory 'coreclr.dll'))) {
        return 'self-contained'
    }
    if ($config.runtimeOptions.framework -and !(Test-Path -LiteralPath (Join-Path $directory 'coreclr.dll'))) {
        return 'framework-dependent'
    }
    throw 'The legacy SoloTerm payload line could not be identified.'
}

function Read-Pe($path) {
    $stream = [IO.File]::OpenRead($path)
    $reader = [IO.BinaryReader]::new($stream)
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Invalid Windows image $path." }
        $stream.Position = 60
        $offset = $reader.ReadInt32()
        $stream.Position = $offset
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw "Expected x64 Windows image $path." }
        $stream.Position = $offset + 92
        $reader.ReadUInt16()
    } finally { $reader.Dispose() }
}

function Read-Media($root) {
    $media = @{
        Managed = Join-Path $root 'managed'
        Framework = Join-Path $root 'framework-dependent/win-x64'
        Native = Join-Path $root 'native-aot/win-x64'
        Common = Join-Path $root 'common/win-x64'
        Launchers = Join-Path $root 'launcher/win-x64'
    }
    foreach ($folder in $media.Values) {
        if (!(Test-Path -LiteralPath $folder -PathType Container)) { throw "The SoloTerm media is missing $folder." }
        foreach ($name in 'coreclr.dll','hostfxr.dll','hostpolicy.dll') {
            if (Test-Path -LiteralPath (Join-Path $folder $name)) { throw "Unexpected bundled runtime file $name in $folder." }
        }
    }
    foreach ($name in 'SoloUI.Terminal.dll','SoloUI.Terminal.deps.json','SoloUI.Terminal.runtimeconfig.json',
        'SoloUI.dll','SoloUI.OneFont.dll','SoloUI.StbImageSharp.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $media.Managed $name) -PathType Leaf)) { throw "The SoloTerm media is missing $name." }
    }
    $config = Get-Content -LiteralPath (Join-Path $media.Managed 'SoloUI.Terminal.runtimeconfig.json') -Raw | ConvertFrom-Json
    if ($config.runtimeOptions.tfm -cne 'net10.0' -or $config.runtimeOptions.framework.name -cne 'Microsoft.NETCore.App' -or
        $config.runtimeOptions.rollForward -cne 'LatestMajor' -or $config.runtimeOptions.includedFrameworks) {
        throw 'The framework-dependent runtime requirements differ from the SoloTerm launchers.'
    }
    $media.Version = [version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $media.Managed 'SoloUI.Terminal.dll')).FileVersion)
    foreach ($flavor in $media.Framework, $media.Native) {
        if (Test-Path -LiteralPath (Join-Path $flavor 'SoloUI.Terminal.dll')) { throw "Managed files must live in the managed media directory." }
        $gui = Join-Path $flavor 'SoloUI.Terminal.exe'
        $cli = Join-Path $flavor 'soloterm.exe'
        if ((Read-Pe $gui) -ne 2 -or (Read-Pe $cli) -ne 3) { throw "The SoloTerm GUI or console subsystem differs in $flavor." }
        foreach ($file in $gui, $cli) {
            if ([version]([Diagnostics.FileVersionInfo]::GetVersionInfo($file).FileVersion) -ne $media.Version) {
                throw "The SoloTerm launcher version differs in $flavor."
            }
        }
    }
    if ((Read-Pe (Join-Path $media.Launchers $launcherNames[0])) -ne 2 -or
        (Read-Pe (Join-Path $media.Launchers $launcherNames[1])) -ne 3) {
        throw 'The stable GUI or command launcher subsystem differs.'
    }
    foreach ($file in 'Console.exe','HandoffProxy.dll','conpty/x64/conpty.dll','conpty/x64/x64/OpenConsole.exe') {
        [void](Read-Pe (Join-Path $media.Common $file))
    }
    foreach ($file in 'SoloTerm-Picker.msix','SoloTerm-Picker.cer') {
        if (!(Test-Path -LiteralPath (Join-Path $media.Common $file) -PathType Leaf)) { throw "The SoloTerm media is missing $file." }
    }
    return $media
}

function Copy-ReleaseLayers($media, [string]$line, [string]$directory) {
    $folders = if ($line -eq 'framework-dependent') { $media.Common, $media.Managed, $media.Framework }
        else { $media.Common, $media.Native }
    foreach ($folder in $folders) {
        foreach ($item in Get-ChildItem -LiteralPath $folder -Force) {
            if (Test-Path -LiteralPath (Join-Path $directory $item.Name)) { throw "Duplicate item in SoloTerm media: $($item.Name)." }
            Copy-Item -LiteralPath $item.FullName -Destination $directory -Recurse
        }
    }
    [IO.File]::WriteAllText((Join-Path $directory '.soloterm-line'), $line)
}

function Test-FrameworkLaunchers($directory) {
    # Launch with the same interactive account and limited token as ordinary console selection.
    try {
        $scheduler = New-Object -ComObject 'Schedule.Service'
        $scheduler.Connect()
        $folder = $scheduler.GetFolder('\')
    } catch { return $false }
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    foreach ($name in 'soloterm.exe','SoloUI.Terminal.exe') {
        $id = 'SoloTermRuntimeProbe-' + [guid]::NewGuid().ToString('N')
        $definition = $scheduler.NewTask(0)
        $definition.Principal.UserId = $sid
        $definition.Principal.LogonType = 3
        $definition.Principal.RunLevel = 0
        $definition.Settings.ExecutionTimeLimit = 'PT8S'
        $definition.Settings.DisallowStartIfOnBatteries = $false
        $definition.Settings.StopIfGoingOnBatteries = $false
        $action = $definition.Actions.Create(0)
        $action.Path = Join-Path $directory $name
        $action.Arguments = '--version'
        $action.WorkingDirectory = $directory
        $task = $null
        try {
            $task = $folder.RegisterTaskDefinition($id, $definition, 2, $sid, $null, 3, $null)
            $previousRun = $task.LastRunTime
            [void]$task.Run($null)
            $deadline = [DateTime]::UtcNow.AddSeconds(8)
            do {
                Start-Sleep -Milliseconds 75
                $observed = $folder.GetTask($id)
            } while ([DateTime]::UtcNow -lt $deadline -and ($observed.LastRunTime -eq $previousRun -or $observed.State -in 2,4))
            if ($observed.LastRunTime -eq $previousRun -or $observed.State -ne 3 -or $observed.LastTaskResult -ne 0) {
                return $false
            }
        } catch { return $false }
        finally {
            if ($task) {
                try { $task.Stop(0) } catch {}
                $folder.DeleteTask($id, 0)
            }
        }
    }
    return $true
}

function Confirm-ReleaseRuntime($directory, $version) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $directory 'soloterm.exe'), '--version')
    $start.WorkingDirectory = $directory
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEndAsync()
        if (!$process.WaitForExit(10000)) {
            $process.Kill()
            $process.WaitForExit()
            throw 'The staged SoloTerm version probe did not exit.'
        }
        if ($process.ExitCode -ne 0 -or $output.GetAwaiter().GetResult().Trim() -cne "SoloTerm $($version.ToString(3))") {
            throw 'The staged SoloTerm launcher did not report the expected release version.'
        }
    } finally { $process.Dispose() }
}

function Remove-Picker([switch]$KeepTrust) {
    Get-AppxPackage -Name $pickerName | Remove-AppxPackage
    if ($KeepTrust) { return }
    $trust = Read-RegistryValue $machine $stateKey 'PickerTrust'
    if ($trust -and !(Get-AppxPackage -AllUsers -Name $pickerName)) {
        $trustedPath = 'Cert:\LocalMachine\TrustedPeople\' + $trust.Data
        if (Test-Path -LiteralPath $trustedPath) { Remove-Item -LiteralPath $trustedPath }
        Set-InstallValue $machine $stateKey 'PickerTrust' $null
    }
}

function Invoke-PickerOperation {
    $installed = Read-RegistryValue $machine $stateKey 'Installation'
    $directory = if ($installed) { $installed.Data[0] }
    if (!(Test-OwnedRelease $directory)) { return 'unavailable' }
    $registered = [bool](Get-AppxPackage -Name $pickerName)
    $selected = Test-SoloTermChoice @(Get-DefaultChoice)
    switch ($Operation) {
        'RegisterPicker' {
            Register-Picker $directory
            Set-InstallValue $user $stateKey 'PickerDisabled' $null
            $registered = [bool](Get-AppxPackage -Name $pickerName)
        }
        'RefreshPicker' {
            if (!(Read-RegistryValue $user $stateKey 'PickerDisabled')) {
                Register-Picker $directory
                $registered = [bool](Get-AppxPackage -Name $pickerName)
            }
        }
        'RemovePicker' {
            if ($selected -and !(Test-AvailableChoice (Read-RegistryValue $user $stateKey 'PreviousDefault'))) {
                return 'choose-another'
            }
            Set-DefaultChoice $false
            Set-InstallValue $user $stateKey 'PickerDisabled' '1'
            if ($registered) { Remove-Picker -KeepTrust }
            $registered = $false
            $selected = $false
        }
    }
    if (!$registered) { return 'unregistered' }
    if ($selected) { return 'default' }
    return 'registered'
}

function Get-ReleaseUse($directory, $processes) {
    $prefix = $directory.TrimEnd('\') + '\'
    foreach ($process in $processes) {
        $image = $process.ExecutablePath
        $launcher = $process.Name -iin @('soloterm.exe','SoloUI.Terminal.exe','Console.exe','OpenConsole.exe')
        if (!$image -and $launcher) { $image = Get-ProcessImage $process.ProcessId }
        if ($image -and $image.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
            "$($process.Name) (PID $($process.ProcessId))"
            continue
        }
        if ($process.Name -ieq 'dotnet.exe' -and $process.CommandLine -and
            $process.CommandLine.IndexOf($prefix, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            "$($process.Name) (PID $($process.ProcessId))"
        }
        if (!$image -and $launcher -and (Get-Process -Id $process.ProcessId -ErrorAction SilentlyContinue)) {
            "$($process.Name) (PID $($process.ProcessId), image unavailable)"
        }
    }
}

function Get-ProcessImage([uint32]$processId) {
    if (!('SoloTermInstallation.ProcessImage' -as [type])) {
        Add-Type -Namespace SoloTermInstallation -Name ProcessImage -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
private static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder path, ref uint length);
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
private static extern bool CloseHandle(IntPtr handle);
public static string Read(uint id) {
    IntPtr process = OpenProcess(0x1000, false, id);
    if (process == IntPtr.Zero) { return null; }
    try {
        uint length = 32768;
        var path = new System.Text.StringBuilder((int)length);
        return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
    } finally { CloseHandle(process); }
}
'@
    }
    return [SoloTermInstallation.ProcessImage]::Read($processId)
}

function Get-SupersededReleases($active) {
    if (!(Test-Path -LiteralPath $releases -PathType Container)) { return }
    foreach ($item in Get-ChildItem -LiteralPath $releases -Directory -Force) {
        if ($item.FullName -ine $active -and (Test-OwnedRelease $item.FullName)) { $item.FullName }
    }
}

function Close-ReleaseRetirement($retirement) {
    foreach ($entry in $retirement.Files) { $entry.Handle.Dispose() }
}

function Assert-ReleaseIdle($directory, $processes) {
    $running = @(Get-ReleaseUse $directory $processes)
    if ($running.Count) {
        throw "Close SoloTerm sessions using $directory and try again. Running: $($running -join ', ')."
    }
}

function Get-ReleaseProcesses {
    Get-CimInstance Win32_Process -Property ProcessId,Name,ExecutablePath,CommandLine
}

function Open-CandidateLaunchImages($directory, $line) {
    $images = @('Console.exe','SoloUI.Terminal.exe','soloterm.exe')
    if ($line -eq 'framework-dependent') { $images += 'SoloUI.Terminal.dll' }
    $imagesHeld = [Collections.Generic.List[object]]::new()
    try {
        foreach ($name in $images) {
            # Appx needs the manifest and source assets. The launch images stay closed to readers until commit.
            $path = Join-Path $directory $name
            $imagesHeld.Add([pscustomobject]@{ Path = $path; Handle = [IO.File]::Open($path, 'Open', 'Read', 'Delete') })
        }
    } catch {
        foreach ($entry in $imagesHeld) { $entry.Handle.Dispose() }
        throw
    }
    return $imagesHeld
}

function Open-ReleaseRetirement($directory, $imagesHeld = @()) {
    $retirement = [pscustomobject]@{
        Path = $directory
        Files = [Collections.Generic.List[object]]::new()
        Directories = [Collections.Generic.List[string]]::new()
    }
    $held = @{}
    foreach ($entry in $imagesHeld) { $held[$entry.Path] = $entry.Handle }
    $retirement.Directories.Add($directory)
    try {
        for ($i = 0; $i -lt $retirement.Directories.Count; $i++) {
            foreach ($item in Get-ChildItem -LiteralPath $retirement.Directories[$i] -Force) {
                if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                    throw "The release contains a redirected path: $($item.FullName)."
                }
                if ($item.PSIsContainer) { $retirement.Directories.Add($item.FullName); continue }
                # Exclude new readers and process launches until activation and deletion finish.
                $handle = $held[$item.FullName]
                if (!$handle) { $handle = [IO.File]::Open($item.FullName, 'Open', 'Read', 'Delete') }
                $retirement.Files.Add([pscustomobject]@{ Path = $item.FullName; Handle = $handle })
            }
        }
    } catch {
        Close-ReleaseRetirement $retirement
        throw "Cannot retire SoloTerm release $directory. Close applications using its files and try again. $($_.Exception.Message)"
    }
    return $retirement
}

function Remove-GuardedRelease($retirement) {
    $ownedMarker = Join-Path $retirement.Path $marker
    $markerEntry = $null
    foreach ($entry in $retirement.Files) {
        if ($entry.Path -ieq $ownedMarker) { $markerEntry = $entry; continue }
        [IO.File]::Delete($entry.Path)
        $entry.Handle.Dispose()
    }
    for ($i = $retirement.Directories.Count - 1; $i -gt 0; $i--) {
        [IO.Directory]::Delete($retirement.Directories[$i])
    }
    if ($markerEntry) {
        [IO.File]::Delete($ownedMarker)
        $markerEntry.Handle.Dispose()
    }
    try { [IO.Directory]::Delete($retirement.Path) }
    catch {
        # Leave an owned marker so maintenance can retry if the directory itself is held.
        [IO.File]::WriteAllText($ownedMarker, '')
        throw
    }
    "Retired SoloTerm release $($retirement.Path)."
}

function Remove-IdleRelease($directory, $processes, $imagesHeld = @()) {
    $retirement = $null
    try {
        Assert-ReleaseIdle $directory $processes
        $retirement = Open-ReleaseRetirement $directory $imagesHeld
        Assert-ReleaseIdle $directory @(Get-ReleaseProcesses)
        Remove-GuardedRelease $retirement
    } catch {
        Write-Warning "Retained SoloTerm release $directory. $($_.Exception.Message)"
    } finally {
        if ($retirement) { Close-ReleaseRetirement $retirement }
    }
}

function Remove-SupersededReleases($active) {
    $superseded = @(Get-SupersededReleases $active)
    if (!$superseded.Count) { return }
    $processes = @(Get-ReleaseProcesses)
    foreach ($directory in $superseded) { Remove-IdleRelease $directory $processes }
}

function Remove-AbandonedStage($directory, $imagesHeld = @()) {
    if (!(Test-OwnedRelease $directory)) { return }
    $active = (Read-RegistryValue $machine $stateKey 'Installation').Data
    $targets = foreach ($id in $choices.Values) {
        $key = Get-ServerKey $id
        (Read-RegistryValue $machine $key 'ServerExecutable').Data
        (Read-RegistryValue $machine $key '').Data
    }
    if (($active -and $active[0] -ieq $directory) -or @($targets | Where-Object {
        $_ -and $_.Trim('"').StartsWith($directory + '\', [StringComparison]::OrdinalIgnoreCase)
    }).Count) {
        Write-Warning "Retained SoloTerm release $directory because an activation route still references it."
        return
    }
    Remove-IdleRelease $directory @(Get-ReleaseProcesses) $imagesHeld
}

function Copy-StableLaunchers($media, $owned, $id, $changes) {
    foreach ($name in $launcherNames) {
        $source = Join-Path $media.Launchers $name
        $destination = Join-Path $installRoot $name
        $exists = [IO.File]::Exists($destination)
        if ($exists -and !$owned) { throw "The stable launcher already belongs to another installation: $destination" }
        if ($exists -and [Convert]::ToBase64String([IO.File]::ReadAllBytes($source)) -ceq
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($destination))) { continue }
        $incoming = Join-Path $installRoot (".$id-incoming-$name")
        $backup = if ($exists) { Join-Path $installRoot (".$id-previous-$name") }
        try {
            [IO.File]::Copy($source, $incoming)
            if ($exists) { [IO.File]::Replace($incoming, $destination, $backup) }
            else { [IO.File]::Move($incoming, $destination) }
            $changes.Add([pscustomobject]@{ Destination = $destination; Backup = $backup })
        } finally { [IO.File]::Delete($incoming) }
    }
}

function Remove-StableLaunchers {
    $removed = $true
    foreach ($name in $launcherNames) {
        $path = Join-Path $installRoot $name
        try { [IO.File]::Delete($path) }
        catch [IO.IOException] {
            $removed = $false
            Write-Warning "The launcher is in use and was retained: $path"
        }
    }
    if ($removed) { Set-InstallValue $machine $stateKey 'StableLaunchers' $null }
}

function Switch-CommandPath($before, $after) {
    $value = Read-RegistryValue $machine $environmentKey 'Path'
    $original = if ($value) { [string]$value.Data } else { '' }
    $segments = if ($original.Length) { ,$original.Split(';') } else { ,@() }
    if ($before -and $before -ieq $after -and @($segments | Where-Object { $_.TrimEnd('\') -ieq $before }).Count) {
        return $true
    }
    if ($before) {
        $segments = @($segments | Where-Object { $_.TrimEnd('\') -ine $before })
    }
    $owned = $false
    if ($after -and !@($segments | Where-Object { $_.TrimEnd('\') -ieq $after }).Count) {
        $segments += $after
        $owned = $true
    }
    $next = $segments -join ';'
    if ($next -cne $original) {
        Set-InstallValue $machine $environmentKey 'Path' $next $(if ($value) { $value.Kind } else { 'ExpandString' })
    }
    return $owned
}

if ($Operation -in 'PickerStatus', 'RegisterPicker', 'RefreshPicker', 'RemovePicker') {
    try { Invoke-PickerOperation }
    catch { Undo-RegistryChanges; throw }
    return
}

if ($Operation -in 'SelectDefault', 'RestoreDefault') {
    try { Set-DefaultChoice ($Operation -eq 'SelectDefault') }
    catch { Undo-RegistryChanges; throw }
    return
}

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this install or uninstall command from an administrator PowerShell.'
}

if ($Operation -eq 'Install' -and !$PublishDirectory) {
    if (!$ReleaseBaseUri) { throw 'Specify the GitHub release download base or pass -PublishDirectory.' }
    $temporary = Join-Path ([IO.Path]::GetTempPath()) ('soloterm-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($temporary) | Out-Null
    $progress = $ProgressPreference
    try {
        $ProgressPreference = 'SilentlyContinue'
        $archive = Join-Path $temporary 'release.zip'
        Invoke-WebRequest -UseBasicParsing -Uri ($ReleaseBaseUri.TrimEnd('/') + '/soloterm-win-x64.zip') -OutFile $archive
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $temporary)
        & (Join-Path $temporary 'Install-Windows.ps1') -PublishDirectory (Join-Path $temporary 'payload')
    } finally {
        $ProgressPreference = $progress
        [IO.Directory]::Delete($temporary, $true)
    }
    return
}

foreach ($directory in $installRoot, $releases) {
    if ((Get-Item -LiteralPath $directory -ErrorAction SilentlyContinue).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "The install directory is a redirected directory: $directory"
    }
}
[IO.Directory]::CreateDirectory($installRoot) | Out-Null
$lock = [IO.File]::Open((Join-Path $installRoot '.install.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$stage = $null
$probeStage = $null
$pendingLink = $null
$priorLink = $null
$linkSwitched = $false
$activated = $false
$candidateImages = @()
$retirements = [Collections.Generic.List[object]]::new()
$launcherChanges = [Collections.Generic.List[object]]::new()
try {
    $installed = Read-RegistryValue $machine $stateKey 'Installation'
    $previous = if ($installed) { $installed.Data[0] }
    $ownsLaunchers = (Read-RegistryValue $machine $stateKey 'StableLaunchers').Data -ceq '1'
    $oldPath = if ($installed -and $installed.Data[1] -eq 'OwnsPath') {
        if ($ownsLaunchers) { $installRoot } else { $previous }
    }
    if ($installed -and !(Test-OwnedRelease $previous)) {
        throw 'The recorded SoloTerm installation does not point to an owned release.'
    }
    if ($Operation -eq 'RetireSuperseded') {
        if (!$previous) { throw 'No active SoloTerm installation is recorded.' }
        Remove-SupersededReleases $previous
        return
    }
    $shell = New-Object -ComObject WScript.Shell
    $hasShortcut = Test-Path -LiteralPath $shortcut -PathType Leaf
    if ($hasShortcut) {
        $target = $shell.CreateShortcut($shortcut).TargetPath
        $ownedShortcut = ($ownsLaunchers -and $target -ieq $launchTarget) -or
            ($previous -and $target -ieq (Join-Path $previous 'SoloUI.Terminal.exe'))
        if (!$ownedShortcut) {
            throw "The Start Menu shortcut already belongs to another installation: $shortcut"
        }
    }

    if ($Operation -eq 'Uninstall') {
        if ((Test-SoloTermChoice @(Get-DefaultChoice)) -and
            !(Test-AvailableChoice (Read-RegistryValue $user $stateKey 'PreviousDefault'))) {
            throw 'Choose another default terminal in the Windows picker before uninstalling SoloTerm.'
        }
        if (!$installed) {
            if ($ownsLaunchers) { Remove-StableLaunchers; $writes.Clear() }
            Remove-Picker
            Remove-SupersededReleases $null
            return
        }
        Set-DefaultChoice $false
        Set-InstallValue $user $stateKey 'PickerDisabled' $null
        [void](Switch-CommandPath $oldPath $null)
        $index = 0
        foreach ($id in $choices.Values) {
            $key = Get-ServerKey $id
            $target = Join-Path $previous $servers[$index++]
            if ((Read-RegistryValue $machine $key 'ServerExecutable').Data -ieq $target) {
                Set-InstallValue $machine $key 'ServerExecutable' $null
                if ((Read-RegistryValue $machine $key '').Data -ieq ('"' + $target + '"')) {
                    Set-InstallValue $machine $key '' $null
                }
            }
        }
        Set-InstallValue $machine $stateKey 'Installation' $null
        if ($hasShortcut) { [IO.File]::Delete($shortcut) }
        if ($ownsLaunchers) { Remove-StableLaunchers }
        $writes.Clear()
        Remove-Picker
        Refresh-ShellPath
        Remove-SupersededReleases $null
        return
    }

    $media = Read-Media (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath
    $line = if ($previous) { Read-ReleaseLine $previous } else { 'framework-dependent' }
    if ($previous) {
        $oldVersion = [version]([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $previous 'SoloUI.Terminal.exe')).FileVersion)
        if ($media.Version -lt $oldVersion) { throw 'SoloTerm release versions must increase.' }
        if ($media.Version -eq $oldVersion) {
            "SoloTerm $oldVersion is already installed."
            Remove-SupersededReleases $previous
            return
        }
    }
    $superseded = @(Get-SupersededReleases $null)
    if ($superseded.Count) {
        $processes = @(Get-ReleaseProcesses)
        foreach ($directory in $superseded) { Assert-ReleaseIdle $directory $processes }
    }
    $id = [guid]::NewGuid().ToString('N')
    $stage = Join-Path $releases $id
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    [IO.File]::WriteAllText((Join-Path $stage $marker), '')
    Copy-ReleaseLayers $media $line $stage
    if (!$previous -and !(Test-FrameworkLaunchers $stage)) {
        $probeStage = $stage
        $line = 'self-contained'
        $id = [guid]::NewGuid().ToString('N')
        $stage = Join-Path $releases $id
        [IO.Directory]::CreateDirectory($stage) | Out-Null
        [IO.File]::WriteAllText((Join-Path $stage $marker), '')
        Copy-ReleaseLayers $media $line $stage
    }
    if ($previous -and $line -eq 'framework-dependent' -and !(Test-FrameworkLaunchers $stage)) {
        throw 'The staged framework-dependent SoloTerm launchers cannot run for this Windows account.'
    }
    Confirm-ReleaseRuntime $stage $media.Version
    Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $stage 'Install-Windows.ps1')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall-Windows.ps1') -Destination (Join-Path $stage 'Uninstall-Windows.ps1')
    $pendingLink = Join-Path $startMenu ('.soloterm-' + $id + '.lnk')
    foreach ($directory in $superseded) { $retirements.Add((Open-ReleaseRetirement $directory)) }
    if ($retirements.Count) {
        # Catch a process admitted between the first census and taking the file leases.
        $processes = @(Get-ReleaseProcesses)
        foreach ($retirement in $retirements) { Assert-ReleaseIdle $retirement.Path $processes }
    }
    $candidateImages = @(Open-CandidateLaunchImages $stage $line)
    Copy-StableLaunchers $media $ownsLaunchers $id $launcherChanges
    Set-InstallValue $machine $stateKey 'StableLaunchers' '1'
    & (Join-Path $media.Launchers $launcherNames[1]) --write-install-shortcut $pendingLink $launchTarget
    if ($LASTEXITCODE -or ![IO.File]::Exists($pendingLink)) { throw 'Could not create the stable Start Menu shortcut.' }

    $index = 0
    foreach ($classId in $choices.Values) {
        $key = Get-ServerKey $classId
        $server = $servers[$index++]
        $existing = Read-RegistryValue $machine $key ''
        if ($existing -and (!$previous -or $existing.Data -ine ('"' + (Join-Path $previous $server) + '"'))) {
            throw "The SoloTerm COM class $classId already belongs to another installation."
        }
        $target = Join-Path $stage $server
        Set-InstallValue $machine $key '' ('"' + $target + '"')
        Set-InstallValue $machine $key 'ServerExecutable' $target
    }
    $ownsPath = Switch-CommandPath $oldPath $installRoot
    $pathOwner = if ($ownsPath) { 'OwnsPath' } else { 'ExternalPath' }
    if ($hasShortcut) {
        $priorLink = Join-Path $startMenu ('.soloterm-prior-' + $id + '.lnk')
        [IO.File]::Replace($pendingLink, $shortcut, $priorLink)
    } else { [IO.File]::Move($pendingLink, $shortcut) }
    $linkSwitched = $true

    $registerPicker = !(Read-RegistryValue $user $stateKey 'PickerDisabled')
    Set-InstallValue $machine $stateKey 'Installation' ([string[]]@($stage, $pathOwner)) 'MultiString'
    # Picker registration is the last fallible activation step. Earlier failures leave the previous picker in place.
    if ($registerPicker) { Register-Picker $stage $media.Version }
    $activated = $true
    $writes.Clear()
    $linkSwitched = $false
    $stage = $null
} catch {
    try {
        if ($linkSwitched) {
            if ($priorLink) { [IO.File]::Replace($priorLink, $shortcut, [NullString]::Value) }
            else { [IO.File]::Delete($shortcut) }
        }
        foreach ($entry in $launcherChanges) {
            if ($entry.Backup) { [IO.File]::Replace($entry.Backup, $entry.Destination, [NullString]::Value) }
            else { [IO.File]::Delete($entry.Destination) }
        }
    } finally { Undo-RegistryChanges }
    throw
} finally {
    try {
        if ($activated) {
            foreach ($entry in $candidateImages) { $entry.Handle.Dispose() }
            "Installed $(Join-Path $installRoot $launcherNames[1])"
            "Payload line: $line"
            if ($registerPicker) { "Sologub's Terminal is available in Windows' default terminal picker." }
            foreach ($retirement in $retirements) {
                try { Remove-GuardedRelease $retirement }
                catch { Write-Warning "Retained SoloTerm release $($retirement.Path). $($_.Exception.Message)" }
            }
            try { Refresh-ShellPath }
            catch { Write-Warning "SoloTerm was installed. The shell PATH notification failed. $($_.Exception.Message)" }
        }
        foreach ($entry in $launcherChanges) {
            if ($entry.Backup -and [IO.File]::Exists($entry.Backup)) { [IO.File]::Delete($entry.Backup) }
        }
        if ($priorLink -and [IO.File]::Exists($priorLink)) { [IO.File]::Delete($priorLink) }
        if ($pendingLink -and [IO.File]::Exists($pendingLink)) { [IO.File]::Delete($pendingLink) }
        # Hand the unpublished images straight to cleanup without reopening a launch interval.
        Remove-AbandonedStage $stage $candidateImages
        Remove-AbandonedStage $probeStage
    } catch {
        Write-Warning "SoloTerm installer cleanup did not complete. $($_.Exception.Message)"
    } finally {
        foreach ($entry in $candidateImages) { $entry.Handle.Dispose() }
        foreach ($retirement in $retirements) { Close-ReleaseRetirement $retirement }
        $lock.Dispose()
    }
}
