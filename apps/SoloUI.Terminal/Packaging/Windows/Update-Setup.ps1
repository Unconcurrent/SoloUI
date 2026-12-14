$ErrorActionPreference = 'Stop'
$setup = $env:SOLOTERM_UPDATE_SETUP
$version = $env:SOLOTERM_UPDATE_VERSION
$handoff = $env:SOLOTERM_UPDATE_MODE -ceq 'install'
$lease = $null
$ownsDownload = $false
$activation = $null
$ownsActivation = $false
$parentLaunch = $null
$helperLaunch = $null
$owner = $null

function Test-Setup {
    $signature = Get-AuthenticodeSignature -LiteralPath $setup
    if ($signature.SignatureType -ne 'Authenticode' -or $signature.Status -ne 'Valid' -or !$signature.SignerCertificate) {
        throw 'Windows did not verify the installer signature.'
    }
    $publisher = $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    if ($publisher -cne 'SeriousBit Srl') {
        throw 'The verified installer publisher does not match SeriousBit Srl.'
    }
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($setup)
    # Inno pads version-resource strings. Use the fixed numeric product version.
    $product = [version]::new($info.ProductMajorPart, $info.ProductMinorPart, $info.ProductBuildPart, $info.ProductPrivatePart)
    if (!$info.ProductName -or $info.ProductName.TrimEnd([char]' ') -cne 'SoloTerm' -or $product -ne [version]"${version}.0") {
        throw 'The signed installer product or version does not match the release listing.'
    }
}

function Wait-RetiringHolder([Diagnostics.Process]$process, [string]$prefix, [int]$milliseconds) {
    $retiring = $null
    $ended = $null
    try {
        if ($process.HasExited) { return $true }
        # Pin this process identity before opening its confirmed-retirement signal.
        $handle = $process.Handle
        try { $retiring = [Threading.EventWaitHandle]::OpenExisting($prefix + $process.Id) }
        catch [Threading.WaitHandleCannotBeOpenedException] { return $process.HasExited }
        if ($retiring.WaitOne(0)) { return $process.HasExited }
        $ended = [Threading.ManualResetEvent]::new($false)
        $ended.SafeWaitHandle = [Microsoft.Win32.SafeHandles.SafeWaitHandle]::new($handle, $false)
        $null = [Threading.WaitHandle]::WaitAny([Threading.WaitHandle[]]@($ended, $retiring), [Math]::Max(0, $milliseconds))
        return $process.HasExited
    } finally {
        if ($null -ne $ended) { $ended.Dispose() }
        if ($null -ne $retiring) { $retiring.Dispose() }
    }
}

try {
    $lease = [IO.File]::Open($setup, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    if (!$handoff) {
        Test-Setup
        exit 0
    }

    $admission = [Threading.Mutex]::new($false, $env:SOLOTERM_UPDATE_LAUNCH_ADMISSION)
    try {
        try { $admitted = $admission.WaitOne(30000) }
        catch [Threading.AbandonedMutexException] { $admitted = $true }
        if (!$admitted) { throw 'The launch boundary is busy. The verified update remains staged.' }
        try {
            $parentLaunch = [Threading.EventWaitHandle]::OpenExisting($env:SOLOTERM_UPDATE_LAUNCH_PREFIX + $env:SOLOTERM_UPDATE_OWNER)
            $helperLaunch = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::ManualReset,
                $env:SOLOTERM_UPDATE_LAUNCH_PREFIX + $PID)
        } finally { $admission.ReleaseMutex() }
    } finally { $admission.Dispose() }
    $owner = [Diagnostics.Process]::GetProcessById([int]$env:SOLOTERM_UPDATE_OWNER)
    # Retain the process object until the handoff ends, so its readiness identity cannot be reused.
    $null = $owner.Handle
    if ($owner.StartTime.ToUniversalTime().ToFileTimeUtc() -ne [long]$env:SOLOTERM_UPDATE_OWNER_START) {
        throw 'Could not identify the SoloTerm process that queued the update.'
    }
    $ownsDownload = $true
    [Console]::WriteLine('ready')
    [Console]::Out.Flush()
    if (!$owner.WaitForExit(120000)) { throw 'SoloTerm is still running. The verified update remains staged.' }

    Test-Setup
    $activation = [Threading.Mutex]::new($false, 'Global\SoloTerm.Update.Activation')
    try { $ownsActivation = $activation.WaitOne(120000) }
    catch [Threading.AbandonedMutexException] { $ownsActivation = $true }
    if (!$ownsActivation) { throw 'Another SoloTerm update is applying. This update remains staged.' }
    if (!(Test-Path -LiteralPath $env:SOLOTERM_UPDATE_READY) -or
        [IO.File]::ReadAllText($env:SOLOTERM_UPDATE_READY).Trim() -cne $version) { exit 0 }
    $attempt = Join-Path ([IO.Path]::GetDirectoryName($env:SOLOTERM_UPDATE_READY)) 'activation-attempt'
    $previous = if (Test-Path -LiteralPath $attempt) { [IO.File]::ReadAllText($attempt) } else { '' }
    if ($previous -cne [string]$env:SOLOTERM_UPDATE_PREVIOUS_ATTEMPT) { exit 0 }
    $installed = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\SoloUI\SoloTerm').Installation[0]
    $active = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $installed 'SoloUI.Terminal.exe'))
    $activeVersion = [version]::new($active.ProductMajorPart, $active.ProductMinorPart, $active.ProductBuildPart, $active.ProductPrivatePart)
    if ($activeVersion -ge [version]"${version}.0") { exit 0 }
    # Join confirmed exits without holding the stage writer; genuine live work defers immediately.
    $releases = [IO.Path]::GetDirectoryName($installed).TrimEnd('\') + '\'
    $retirement = [Diagnostics.Stopwatch]::StartNew()
    foreach ($process in Get-Process -Name 'SoloUI.Terminal','soloterm' -ErrorAction SilentlyContinue) {
        try {
            if ($process.HasExited) { continue }
            try { $path = $process.MainModule.FileName }
            catch { if ($process.HasExited) { continue }; throw }
            if (!$path) { throw 'Could not identify a SoloTerm holder. The verified update remains staged.' }
            if ($path.StartsWith($releases, [StringComparison]::OrdinalIgnoreCase)) {
                if (!(Wait-RetiringHolder $process $env:SOLOTERM_UPDATE_LAUNCH_PREFIX ([int](120000 - $retirement.ElapsedMilliseconds)))) {
                    throw 'Another SoloTerm process still owns the installation. The verified update remains staged.'
                }
            }
        } finally { $process.Dispose() }
    }
    if (!(Test-Path -LiteralPath $env:SOLOTERM_UPDATE_READY) -or
        [IO.File]::ReadAllText($env:SOLOTERM_UPDATE_READY).Trim() -cne $version) { exit 0 }
    $claim = "$attempt.$([Guid]::NewGuid().ToString('N'))"
    [IO.File]::WriteAllText($claim, [Guid]::NewGuid().ToString('N'))
    if (Test-Path -LiteralPath $attempt) { [IO.File]::Replace($claim, $attempt, $null) }
    else { [IO.File]::Move($claim, $attempt) }
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG="' + (Join-Path ([IO.Path]::GetDirectoryName($setup)) 'setup.log') + '"')
    $installer = Start-Process -FilePath $setup -ArgumentList $arguments -WorkingDirectory ([IO.Path]::GetDirectoryName($setup)) -PassThru
    try {
        $installer.WaitForExit()
        if ($installer.ExitCode -ne 0) { throw "SoloTerm installation was deferred with exit code $($installer.ExitCode)." }
    }
    finally {
        $installer.Dispose()
    }
}
catch {
    if ($ownsDownload) {
        [IO.File]::WriteAllText((Join-Path ([IO.Path]::GetDirectoryName($setup)) 'activation.log'), $_.Exception.Message)
    } else {
        [Console]::Error.WriteLine($_.Exception.Message)
    }
    exit 1
}
finally {
    if ($null -ne $parentLaunch) { [void]$parentLaunch.Set(); $parentLaunch.Dispose() }
    if ($null -ne $helperLaunch) { [void]$helperLaunch.Set(); $helperLaunch.Dispose() }
    if ($null -ne $owner) { $owner.Dispose() }
    if ($ownsActivation) { $activation.ReleaseMutex() }
    if ($null -ne $activation) { $activation.Dispose() }
    if ($null -ne $lease) { $lease.Dispose() }
    # Retain the verified stage through refusal, consent cancellation and live holders.
    # A later installed launch retires it only after observing the activated version.
}
