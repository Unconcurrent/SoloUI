# The startup command runs after profiles and before ConsoleHost asks PSReadLine for its first line.
if ($__SoloTermHistoryPath -and $PSVersionTable.PSVersion.Major -ge 7 -and (Get-Module PSReadLine)) {
    & {
        $options = PSReadLine\Get-PSReadLineOption
        if ($options.HistorySaveStyle -eq 'SaveNothing') { return }

        $file = $Host.Name + '_history.txt'
        $comparison = [StringComparison]::Ordinal
        if ($IsWindows) {
            $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
            try {
                if ($identity.User.Value -ne $__SoloTermHistoryAccount) { return }
            }
            finally { $identity.Dispose() }
            $defaultHistory = [IO.Path]::Combine([Environment]::GetFolderPath('ApplicationData'),
                'Microsoft', 'Windows', 'PowerShell', 'PSReadLine', $file)
            $comparison = [StringComparison]::OrdinalIgnoreCase
        } else {
            if ([Environment]::UserName -cne $__SoloTermHistoryAccount) { return }
            $data = $env:XDG_DATA_HOME
            if (!$data -and $env:HOME) { $data = [IO.Path]::Combine($env:HOME, '.local', 'share') }
            if (!$data) { return }
            $defaultHistory = [IO.Path]::Combine($data, 'powershell', 'PSReadLine', $file)
        }
        if ([string]::Equals($options.HistorySavePath, $defaultHistory, $comparison)) {
            PSReadLine\Set-PSReadLineOption -HistorySavePath $__SoloTermHistoryPath
        }
    }
}
Remove-Variable __SoloTermHistoryPath, __SoloTermHistoryAccount -ErrorAction Ignore

# Leave hosts without an interactive read hook on their normal prompt.
if ($function:PSConsoleHostReadLine) {
    $global:__SoloTermReadLine = $function:PSConsoleHostReadLine
    $global:__SoloTermPrompt = $function:prompt

    function global:PSConsoleHostReadLine {
        $line = & $global:__SoloTermReadLine
        if (![string]::IsNullOrWhiteSpace($line)) {
            [Console]::Write(([string][char]27) + ']133;C;soloterm=1' + [char]7)
        }
        $line
    }

    function global:prompt {
        $success = $?
        [Console]::Write(([string][char]27) + ']133;D;soloterm=1' + [char]7 + [char]27 + ']133;A' + [char]7)
        $location = $ExecutionContext.SessionState.Path.CurrentLocation
        if ($location.Provider.Name -eq 'FileSystem') {
            $uri = $null
            if ([Uri]::TryCreate($location.ProviderPath, [UriKind]::Absolute, [ref]$uri) -and $uri.IsFile) {
                if ($uri.IsUnc) {
                    if ([Environment]::OSVersion.Platform -eq 'Win32NT') {
                        [Console]::Write(([string][char]27) + ']7;soloterm-unc;' + $uri.AbsoluteUri + [char]7)
                    }
                } else {
                    [Console]::Write(([string][char]27) + ']7;' + $uri.AbsoluteUri + [char]7)
                }
            }
        }
        if (!$success) {
            Write-Error 'Previous command failed' -ErrorAction Ignore
        }
        & $global:__SoloTermPrompt
    }
}
