using System.Runtime.CompilerServices;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Console;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private readonly ConditionalWeakTable<TerminalView, DirectoryReport> _reportedDirectories = new();

    private Task CaptureInitialStartup()
    {
        var initial = new List<Task>();
        foreach (var page in _tabs.Pages)
        {
            if (page.Content is not { } root) { continue; }
            foreach (var pane in Panes(root)) { initial.Add(pane.LaunchResult.Task); }
        }
        return Task.WhenAll(initial);
    }

    private TerminalView NewPane(TerminalView? source, TerminalLaunch? launch = null, TerminalSession? delegatedSession = null,
        TaskCompletionSource<string?>? startup = null)
    {
        var profile = launch?.Profile ?? (source is null ? _profile : source.Profile with
        {
            WorkingDirectory = source.LaunchDirectory,
            Actions = source.CurrentActions,
            TabNames = source.CurrentTabNames,
        });
        string? callerDirectory = launch?.CallerDirectory ?? source?.CallerDirectory;
        string? notice = null;
        if (launch is null && source is { ConfigPath: null, UserConfigPath: { } configPath })
        {
            profile = RefreshShellSettings(profile, configPath, out notice);
        }
        string? directory = ResolveStartingDirectory(profile, source, callerDirectory,
            newShell: launch?.Command is null && delegatedSession is null, ref notice);
        var pane = new TerminalView(profile with { WorkingDirectory = directory },
            launch?.Command, initialLaunch: launch is not null && startup is null, delegatedSession, launchResult: startup)
        {
            ConfigPath = launch is null ? source?.ConfigPath : launch.ConfigPath,
            UserConfigPath = launch is null ? source?.UserConfigPath : launch.UserConfigPath,
            LaunchDirectory = profile.WorkingDirectory,
            CallerDirectory = callerDirectory,
            StartupNotice = notice,
        };
        pane.WorkingDirectoryChanged = report => OnDirectoryReport(pane, report);
        return pane;
    }

    private static void OnDirectoryReport(TerminalView pane, string report)
    {
        if (pane.IsDisposed || pane.Window is not TerminalWindow && !pane.ServiceOwnsLifetime) return;
        string? directory = TerminalDirectory.ReadReport(report);
        pane.SetLinkDirectory(directory);
        if (directory is null && pane.ReportsPowerShellUnc) { directory = TerminalDirectory.ReadPowerShellUnc(report); }
        if (pane.Window is TerminalWindow owner)
        {
            owner.RememberDirectory(pane, directory, report);
        }
        else if (directory is { } reported)
        {
            pane.SetLocalNamingReport(reported);
            pane.SavedDirectory = reported;
        }
        else if (TerminalDirectory.ReadRemoteReport(report) is { } remote)
        {
            pane.SetRemoteNamingReport(remote);
        }
    }

    private string? ResolveStartingDirectory(TerminalProfile profile, TerminalView? source, string? callerDirectory,
        bool newShell, ref string? notice)
    {
        if (profile.WorkingDirectory is { } explicitDirectory) { return explicitDirectory; }
        if (newShell && profile.StartingDirectoryMode == StartingDirectoryMode.Manual && profile.ManualDirectory is { } manual)
        {
            if (Path.IsPathFullyQualified(manual) && Directory.Exists(manual)) { return manual; }
            notice = "The saved starting directory is unavailable. Using the inherited directory.";
        }
        return InheritedDirectory(source) ?? callerDirectory;
    }

    private static TerminalProfile RefreshShellSettings(TerminalProfile profile, string path, out string? notice)
    {
        try
        {
            var current = TerminalProfileLoader.ReadAutomatic(path, TextWriter.Null);
            notice = null;
            return profile with
            {
                Shell = current.Shell,
                ShellArguments = current.ShellArguments,
                DefaultShell = current.DefaultShell,
                StartingDirectoryMode = current.StartingDirectoryMode,
                ManualDirectory = current.ManualDirectory,
            };
        }
        catch (Exception error) when (TerminalSettingsEditor.IsFileError(error))
        {
            notice = $"Using the previous shell settings. {error.Message}";
            return profile;
        }
    }

    private string? InheritedDirectory(TerminalView? source)
    {
        if (source is not { IsDisposed: false } || source.Window != this ||
            !_reportedDirectories.TryGetValue(source, out var reported))
        {
            return source is { ServiceOwnsLifetime: true, SavedDirectory: { } saved } && Directory.Exists(saved) ? saved : null;
        }
        if (reported.InheritanceWithdrawn) return null;
        if (Directory.Exists(reported.Path)) return reported.Path;
        reported.InheritanceWithdrawn = true;
        return null;
    }

    private void RememberDirectory(TerminalView pane, string? directory, string report)
    {
        var previous = NamingDirectory(pane, out bool previouslyReported);
        if (directory is { } path)
        {
            pane.SetLocalNamingReport(path);
            var reported = _reportedDirectories.GetValue(pane, static _ => new());
            reported.InheritanceWithdrawn = false;
            reported.Path = path;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.Equals(pane.FallbackDirectory, path, comparison))
            {
                pane.FallbackDirectory = null;
                if (!string.Equals(pane.SavedDirectory, path, comparison))
                {
                    pane.SavedDirectory = path;
                    RequestSessionCheckpoint();
                }
            }
        }
        else
        {
            _reportedDirectories.Remove(pane);
            if (TerminalDirectory.ReadRemoteReport(report) is { } remote) { pane.SetRemoteNamingReport(remote); }
        }
        if (previous != NamingDirectory(pane, out bool reportedName) || previouslyReported != reportedName)
            PaneTitleChanged(pane);
    }

    private sealed class DirectoryReport
    {
        internal string Path { get; set; } = string.Empty;
        internal bool InheritanceWithdrawn { get; set; }
    }
}
