using System.Text;
using SoloUI.Controls;
using SoloUI.Platform;
using SoloUI.Terminal.Session;
using SoloUI.Text;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private SessionWorkspace? _workspace;
    private SessionGroup? _sessionGroup;
    private UITimer? _sessionTimer;
    private Task? _checkpoint;
    private bool _checkpointRequested;
    private bool _reportedCheckpointFailure;
    private bool _restoringSession;

    internal void BeginSessionTracking()
    {
        if (_workspace is null || Host is null) { return; }
        if (_sessionGroup is null && _workspace.Enabled && _workspace.Open(restore: false).FirstOrDefault() is { } group)
        {
            _sessionGroup = group;
            TrackDesktopSession(group);
        }
        if (_sessionGroup is null || _sessionTimer is not null) { return; }
        var timer = new UITimer(this) { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) => CheckpointSessionAsync();
        _sessionTimer = timer;
        timer.Start();
        RequestSessionCheckpoint();
    }

    private void TrackDesktopSession(SessionGroup group) => SetDesktopSession(new(group.Id, group.Saved?.DesktopSession,
        () => group.Current && OwnedTabs.Any(), RequestSessionCheckpoint));

    private void RequestSessionCheckpoint()
    {
        if (_sessionGroup is null || _closing || _restoringSession || Host is null) { return; }
        Application.Dispatcher.Post(CheckpointSessionAsync);
    }

    private async ValueTask CheckpointSessionAsync()
    {
        if (_sessionGroup is not { Current: true })
        {
            SetDesktopSession(null);
            return;
        }
        _checkpointRequested = true;
        if (_checkpoint is { IsCompleted: false } pending)
        {
            await pending;
            return;
        }
        await (_checkpoint = SaveCheckpointsAsync());
    }

    private async Task SaveCheckpointsAsync()
    {
        while (_checkpointRequested && _sessionGroup is { Current: true } group)
        {
            _checkpointRequested = false;
            try
            {
                var panes = new List<TerminalView>();
                var tabs = new List<SavedTab>();
                Guid selected = default;
                foreach (var page in OwnedTabs)
                {
                    if (page.Content is not { } content || !_titles.TryGetValue(page, out var title) ||
                        SaveLayout(content, panes) is not { } layout) { continue; }
                    tabs.Add(new(title.SessionId, title.Provisional, title.Active.SessionId, layout, IsTabHidden(page)));
                    if (page == _tabs.SelectedPage) { selected = title.SessionId; }
                }

                var saved = new SavedWindow(group.Id, [.. tabs], selected, CaptureSessionPlacement(), DesktopSession?.Token);
                var retained = panes.Select(pane => pane.SessionId).ToHashSet();
                foreach (var pane in panes)
                {
                    if (pane.IsDisposingOrDisposed) { continue; }
                    var revision = (pane.OutputRevision, pane.Columns, pane.Rows);
                    if (revision == pane.CheckpointRevision) { continue; }
                    using var output = SessionTranscript.Capture(pane.Screen);
                    await group.WriteAsync(group.TranscriptPath(pane.SessionId), output.GetBuffer().AsMemory(0, (int)output.Length));
                    pane.CheckpointRevision = revision;
                }
                if (!_checkpointRequested) { await group.CommitAsync(saved, retained); }
                _reportedCheckpointFailure = false;
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error))
            {
                if (!_reportedCheckpointFailure && SettingsPane() is { } pane)
                {
                    pane.ShowFeedback("Could not save this session. " + error.Message);
                }
                _reportedCheckpointFailure = true;
            }
        }
    }

    private SavedLayout? SaveLayout(Control control, List<TerminalView> panes)
    {
        if (control is TerminalView pane)
        {
            if (pane.ServiceOwnsLifetime || pane.AutomationOwner is not null) return null;
            panes.Add(pane);
            string? directory = pane.SavedDirectory ?? pane.Profile.WorkingDirectory;
            return new(new(pane.SessionId, directory, pane.Profile.DefaultShell, pane.SessionTitle ?? pane.LaunchTitle,
                pane.IsElevated, pane.KeepSavedCommand, pane.CellHeight / 1.35f, pane.FontZoomOffset), Visible: pane.Visible);
        }
        if (control is not SplitView { First: { } first, Second: { } second } split) { return null; }
        var before = SaveLayout(first, panes);
        var after = SaveLayout(second, panes);
        if (before is null || after is null) return before ?? after;
        SavedDock? savedDock = split is TerminalDockSplit { Header: { } header } dock &&
            _titles.TryGetValue(header, out var title) ?
            new(title.SessionId, title.Provisional, title.Active.SessionId, dock.DockFirst) : null;
        return new(null, before, after, split.Orientation, split.SplitterPosition, split.Visible, savedDock);
    }

    private SavedPlacement? CaptureSessionPlacement()
    {
        if (Host is not { IsConfigured: true } host || (host.NormalDesktopPlacement ?? StartupPlacement) is not { } placement)
        {
            return null;
        }
        return new(placement.Size.Width, placement.Size.Height, placement.Position?.Coordinates,
            placement.Position?.Origin.X ?? 0, placement.Position?.Origin.Y ?? 0,
            host.Configuration.State == WindowState.Maximized);
    }

    private bool RestoreSession(TerminalLaunch? launch)
    {
        if (_sessionGroup?.Saved is not { } saved) { return false; }
        if (saved.Placement is { } placement && ValidExtent(placement.Width) && ValidExtent(placement.Height))
        {
            var origin = placement.Coordinates is { } provider && Enum.IsDefined(provider) &&
                Math.Abs(placement.X) <= 1000000 && Math.Abs(placement.Y) <= 1000000
                ? new DesktopWindowPosition(provider, new(placement.X, placement.Y)) : (DesktopWindowPosition?)null;
            Size = new(placement.Width, placement.Height);
            StartupPlacement = new(Size, origin);
            State = placement.Maximized ? WindowState.Maximized : WindowState.Normal;
        }
        _restoringSession = true;
        var identities = new HashSet<Guid>();
        int selected = 0;
        foreach (var tab in saved.Tabs)
        {
            if (tab is null || tab.Id == Guid.Empty || !identities.Add(tab.Id) ||
                RestoreLayout(tab.Layout, launch, identities, depth: 0) is not { } root) { continue; }
            var pane = Panes(root).FirstOrDefault(entry => entry.SessionId == tab.ActivePane && entry.Visible) ??
                Panes(root).FirstOrDefault(entry => entry.Visible);
            if (pane is null)
            {
                ShowAll(root);
                pane = Panes(root).First();
            }
            if (tab.Id == saved.SelectedTab) { selected = _tabs.Pages.Count; }
            AddTab(pane, tab.Title, root, tab.Id);
            if (tab.Hidden)
            {
                var page = _tabs.Pages[^1];
                Application.Dispatcher.Post(() => { if (!_closing && page.Parent == _tabs) HideTab(page); });
            }
        }
        _restoringSession = false;
        Select(selected);
        return _tabs.Pages.Count > 0;
    }

    private Control? RestoreLayout(SavedLayout? layout, TerminalLaunch? launch, HashSet<Guid> identities, int depth)
    {
        if (layout is null || depth > 16) { return null; }
        if (layout.Pane is { } saved)
        {
            if (saved.Id == Guid.Empty || !identities.Add(saved.Id)) { return null; }
            return RestorePane(saved, launch, layout.Visible);
        }
        var first = RestoreLayout(layout.First, launch, identities, depth + 1);
        var second = RestoreLayout(layout.Second, launch, identities, depth + 1);
        if (first is null || second is null) { return first ?? second; }
        var orientation = layout.Orientation == Orientation.Vertical ? Orientation.Vertical : Orientation.Horizontal;
        SplitView? dock = null;
        if (layout.Dock is { } savedDock && savedDock.Id != Guid.Empty && identities.Add(savedDock.Id))
        {
            var moving = savedDock.First ? first : second;
            var active = Panes(moving).FirstOrDefault(pane => pane.SessionId == savedDock.ActivePane) ?? Panes(moving).First();
            dock = new TerminalDockSplit(NewTabHeader(active, savedDock.Title, savedDock.Id), savedDock.First, orientation);
        }
        var split = dock ?? new SplitView
        {
            Orientation = orientation,
            FixedPane = FixedPane.None,
            ShowFocusedPaneIndicator = true,
            UseOpaqueSplitter = true,
        };
        split.First = first;
        split.Second = second;
        split.Visible = layout.Visible;
        if (float.IsFinite(layout.Position) && layout.Position >= 0) { split.SplitterPosition = layout.Position; }
        return split;
    }

    internal bool Reconnect(Guid id)
    {
        foreach (var page in OwnedTabs)
        {
            if (page.Content is not { } root) { continue; }
            foreach (var pane in Panes(root))
            {
                if (pane.SessionId != id) { continue; }
                pane.Reconnecting = true;
                return true;
            }
        }
        return false;
    }

    internal void AddRecoveredPane(Guid id)
    {
        var pane = new TerminalView(_profile)
        {
            SessionId = id,
            Reconnecting = true,
            ConfigPath = _configPath,
            UserConfigPath = _userConfigPath,
        };
        pane.WorkingDirectoryChanged = report => OnDirectoryReport(pane, report);
        AddTab(pane, null);
    }

    private TerminalView RestorePane(SavedPane saved, TerminalLaunch? launch, bool visible)
    {
        string? notice = null;
        string? directory = saved.Directory;
        // The ordinary user cannot probe a root-only directory. The elevated provider starts the saved shell there.
        bool deferDirectoryCheck = OperatingSystem.IsLinux() && SupportsElevatedTabs && saved is { Elevated: true, External: false };
        bool unavailable = !Path.IsPathFullyQualified(directory ?? "") || !deferDirectoryCheck && !Directory.Exists(directory);
        if (unavailable)
        {
            if (directory is not null) { notice = $"Saved directory unavailable: {directory}. A fallback directory will be used."; }
            directory = ResolveStartingDirectory(_profile, null, launch?.CallerDirectory, newShell: true, ref notice);
        }
        var pane = new TerminalView(_profile with { WorkingDirectory = directory, DefaultShell = saved.Shell })
        {
            SessionId = saved.Id,
            SavedDirectory = saved.Directory,
            FallbackDirectory = unavailable && saved.Directory is not null ? directory ?? Environment.CurrentDirectory : null,
            Visible = visible,
            ConfigPath = launch?.ConfigPath,
            UserConfigPath = launch?.UserConfigPath,
            CallerDirectory = launch?.CallerDirectory,
            StartupNotice = notice,
        };
        pane.SetRestoredState(saved);
        pane.WorkingDirectoryChanged = report => OnDirectoryReport(pane, report);
        if (saved.ZoomOffset is { } offset)
        {
            if (float.IsFinite(offset) && offset != 0) { pane.Zoom(offset); }
        }
        else if (float.IsFinite(saved.Zoom) && saved.Zoom is >= 8 and <= 48)
        {
            int zoom = (int)MathF.Round(saved.Zoom - _profile.FontSize);
            if (zoom != 0) { pane.Zoom(zoom); }
        }
        try
        {
            using var file = File.OpenRead(_sessionGroup!.TranscriptPath(saved.Id));
            pane.LoadRetainedHistory(SessionTranscript.Read(file), showHistory: saved.External || saved.Elevated);
            pane.CheckpointRevision = (pane.OutputRevision, pane.Columns, pane.Rows);
        }
        catch (Exception error) when (SessionWorkspace.IsFileError(error) ||
            error is InvalidDataException or FormatException or DecoderFallbackException)
        {
            if (error is not FileNotFoundException)
            {
                pane.StartupNotice = "The saved output for this pane could not be read.";
            }
        }
        return pane;
    }

    internal string? HistoryPathFor(TerminalView pane) =>
        _sessionGroup is { Current: true } group ? group.HistoryPath(pane.SessionId) : null;

    internal void RememberStartedPane() => RequestSessionCheckpoint();

    private StackPanel CreateSessionSettings(Dialog dialog)
    {
        var body = new StackPanel { Spacing = 8, Padding = new(12) };
        if (_workspace is not { } workspace)
        {
            body.Controls.Add(new Label { Text = "Session restoration requires a saved configuration.", Wrapping = TextWrapping.Wrap });
            return body;
        }

        var enabled = new CheckBox
        {
            Text = "Restore terminal sessions on startup",
            IsChecked = workspace.Enabled,
            Name = "RestoreSessions",
        };
        var status = new Label { Wrapping = TextWrapping.Wrap };
        var clear = new Button { Text = "Clear saved sessions", HorizontalAlignment = Alignment.Start, Enabled = workspace.Enabled };
        var forget = new Button
        {
            Text = "Forget this window",
            HorizontalAlignment = Alignment.Start,
            Enabled = _sessionGroup is { Current: true },
        };
        string unavailableHistory = OperatingSystem.IsWindows() ? "" :
            " Fish history in an unavailable data home is removed after that home returns and SoloTerm opens a workspace.";
        string clearMessage = "Saved windows will be forgotten. Open shells keep running. Their saved files are "
            + "removed after they close." + unavailableHistory;
        bool updating = false;
        enabled.CheckedChanged += async (_, _) =>
        {
            if (updating) { return; }
            bool turnOn = enabled.IsChecked == true;
            try
            {
                if (!turnOn && !await ConfirmRemoval("Turn off session restoration?", clearMessage))
                {
                    updating = true;
                    enabled.IsChecked = true;
                    updating = false;
                    return;
                }
                workspace.SetEnabled(turnOn);
                if (_sessionGroup is { Current: false } previous)
                {
                    _sessionTimer?.Stop();
                    _sessionTimer = null;
                    RememberRetiredSession(previous);
                    _sessionGroup = null;
                    SetDesktopSession(null);
                }
                if (turnOn) { BeginSessionTracking(); }
                clear.Enabled = turnOn;
                forget.Enabled = _sessionGroup is { Current: true };
                status.Text = turnOn ? "Session restoration is on."
                    : "Session restoration is off. Saved files still used by open windows are removed when they close."
                        + unavailableHistory;
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error)) { status.Text = error.Message; }
        };
        clear.Click += async (_, _) =>
        {
            if (!await ConfirmRemoval("Clear saved sessions?", clearMessage)) { return; }
            try
            {
                workspace.Clear();
                SetDesktopSession(null);
                forget.Enabled = false;
                status.Text = "Saved sessions forgotten. Open windows stay live and their saved files are removed when they close."
                    + unavailableHistory;
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error)) { status.Text = error.Message; }
        };
        forget.Click += async (_, _) =>
        {
            if (!await ConfirmRemoval("Forget this window?", "This window stays open and will not reopen on the next startup.")) { return; }
            try
            {
                if (_sessionGroup is { } group)
                {
                    await group.DiscardAsync();
                    SetDesktopSession(null);
                    _sessionTimer?.Stop();
                    forget.Enabled = false;
                    status.Text = "This window stays open. Its saved files are removed when it closes." + unavailableHistory;
                }
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error)) { status.Text = error.Message; }
        };
        body.Controls.Add(enabled);
        body.Controls.Add(new Label
        {
            Text = "SoloTerm saves open tabs, working directories and retained text on this computer. "
                + "Saved text can include private commands and output.",
            Wrapping = TextWrapping.Wrap,
        });
        body.Controls.Add(new Label
        {
            Text = "New interactive Zsh, Bash, and Fish shells keep separate Up-arrow history in each pane. "
                + "PowerShell 7 does the same when PSReadLine uses its default history path.",
            Wrapping = TextWrapping.Wrap,
        });
        body.Controls.Add(clear);
        body.Controls.Add(forget);
        body.Controls.Add(status);
        return body;

        async ValueTask<bool> ConfirmRemoval(string title, string message)
        {
            var decision = await MessageDialog.ShowAsync(dialog, message,
                new() { Title = title, Buttons = MessageDialogButtons.YesNo, Icon = MessageDialogIcon.Warning }, preferCancel: true);
            return decision.IsSuccess && decision.Value == DialogResult.Yes;
        }
    }

    private readonly List<SessionGroup> _retiredSessionGroups = [];
    private void RememberRetiredSession(SessionGroup group) => _retiredSessionGroups.Add(group);

    private void ReleaseSessionGroups()
    {
        _sessionTimer?.Stop();
        _sessionGroup?.Dispose();
        _sessionGroup = null;
        foreach (var group in _retiredSessionGroups) { group.Dispose(); }
        _retiredSessionGroups.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                ReleaseExtensionViews();
                ReleaseHiddenTabs();
            }
            base.Dispose(disposing);
        }
        finally { if (disposing && Host is null) { ReleaseSessionGroups(); } }
    }
}

