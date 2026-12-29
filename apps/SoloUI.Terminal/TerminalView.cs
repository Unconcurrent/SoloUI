using System.Drawing;
using SoloUI.Controls.Terminal;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Console;
using SoloUI.Terminal.Platform.Windows;

namespace SoloUI.Terminal;

internal sealed partial class TerminalView : TerminalControl, ITerminalOutputFileLinkHandler
{
    private readonly TerminalProfile _profile;
    private readonly TerminalCommand? _command;
    private readonly bool _initialLaunch;
    private readonly bool _tracksOriginalClient;
    private TerminalSession? _session;
    private TerminalSession? _delegatedSession;
    private Task? _retirement;
    private Task? _startupTask;
    private CancellationTokenSource? _startupCancellation;
    private long _fontRevision = -1;
    private bool _leaderExited;
    private bool _transportFailed;

    protected override int DefaultBackgroundOpacityPercent => Window?.EffectiveBackdrop.OpacityPercent ?? 100;

    protected override void OnPaintBackground(in PaintContext context)
    {
        if (Window is not TerminalWindow || Surface?.Host?.Offscreen is not null) { base.OnPaintBackground(context); }
    }

    internal override (Color Color, RelativeLinearGradient? Gradient) ResolveDefaultBackground()
    {
        if (Window is TerminalWindow window && _profile.UsesDefaultWindowsBackground &&
            BackColor.ToArgb() == TerminalAppearance.Default.Background.ToArgb())
        {
            return WindowsTerminalStyle.PaneBackground(window.Backdrop);
        }
        return base.ResolveDefaultBackground();
    }

    internal TerminalView(TerminalProfile profile, TerminalCommand? command = null, bool initialLaunch = false,
        TerminalSession? delegatedSession = null, TaskCompletionSource<string?>? launchResult = null)
        : base(profile.Appearance, keyboardFlagCeiling: null)
    {
        _profile = profile;
        CurrentActions = profile.Actions;
        CurrentTabNames = profile.TabNames;
        LaunchTabDirectory = TabNameDirectory.Local(profile.WorkingDirectory ?? Environment.CurrentDirectory);
        _command = command;
        LaunchTitle = command is null ? null : Path.GetFileName(command.Executable);
        _initialLaunch = initialLaunch;
        LaunchResult = launchResult ?? new(TaskCreationOptions.RunContinuationsAsynchronously);
        _delegatedSession = delegatedSession;
        _tracksOriginalClient = command is not null || delegatedSession?.TracksOriginalClient == true;
        HasRunningCommand = _tracksOriginalClient;
        Screen.OutputDirectory = profile.WorkingDirectory ?? Environment.CurrentDirectory;
        LinkHandler = this;
    }

    internal int? ExitCode { get; private set; }
    internal TerminalProfile Profile => _profile;
    internal override bool UseBlockCursor => OperatingSystem.IsMacOS();
    internal string? ConfigPath { get; init; }
    internal string? UserConfigPath { get; init; }
    internal string? LaunchDirectory { get; init; }
    internal string? CallerDirectory { get; init; }
    internal TaskCompletionSource<string?> LaunchResult { get; }
    internal string? StartupNotice { get; set; }
    internal string? LaunchTitle { get; private set; }
    internal bool IsElevated { get; private set; }
    internal bool HasRunningCommand { get; private set; }
    internal bool ReportsPowerShellUnc { get; set; }
    internal bool Reconnecting { get; set; }
    internal Guid SessionId { get; init; } = Guid.NewGuid();
    internal Guid ScriptId { get; } = Guid.NewGuid();
    internal bool ServiceOwnsLifetime { get; set; }
    internal Action<TerminalView>? AutomationOwner { get; set; }
    internal string? SavedDirectory { get; set; }
    private (TerminalDirectory.NamingLocation Location, bool Structured)? _remoteNaming;
    private bool _localNamingFromTitle;
    internal TabNameDirectory? LocalNamingDirectory { get; private set; }
    internal TabNameDirectory? RemoteNamingDirectory => _remoteNaming?.Location.Directory;
    internal void SetLocalNamingReport(string path)
    {
        if (LocalNamingDirectory is not { } previous || previous.Path != path)
            LocalNamingDirectory = TabNameDirectory.Local(path);
        _localNamingFromTitle = false;
        _remoteNaming = null;
    }
    internal void SetRemoteNamingReport(TerminalDirectory.NamingLocation report) => _remoteNaming = (report, true);
    internal string? FallbackDirectory { get; set; }
    internal (ulong Revision, int Columns, int Rows)? CheckpointRevision { get; set; }
    internal bool KeepSavedCommand => _tracksOriginalClient || _savedExternal;
    internal bool AwaitingSavedElevation => _savedElevation;
    private string? _restoredTitle;
    internal string? SessionTitle => _restoredTitle ?? ReportedTitle;
    private bool _savedExternal;
    private bool _savedElevation;

    internal void SetRestoredState(Session.SavedPane saved)
    {
        _restoredTitle = saved.Title;
        _savedExternal = saved.External;
        _savedElevation = saved.Elevated && !saved.External;
        IsElevated = saved.Elevated;
    }

    internal override void ShellActivityChanged(bool running)
    {
        if (!_tracksOriginalClient && _session is not null && !_leaderExited) { SetBusy(running); }
    }

    private void SetBusy(bool value)
    {
        if (HasRunningCommand == value) { return; }
        HasRunningCommand = value;
        if (!value) { StopProgramTextTracking(); }
        if (Window is TerminalWindow owner)
        {
            if (value) { StartProgramTextTracking(owner.Application); }
            owner.PaneActivityChanged(this);
        }
    }

    internal void AcceptElevation(ElevatedTerminalHost host, string? notice, string? title)
    {
        _delegatedSession = new TerminalSession(host);
        _savedElevation = false;
        ClearSessionAction();
        IsElevated = true;
        LaunchTitle = title;
        if (notice is not null) { StartupNotice = StartupNotice is null ? notice : $"{StartupNotice} {notice}"; }
    }

    internal override void TerminalTitleChanged()
    {
        if (TerminalDirectory.ReadNamingTitle(ReportedTitle) is { } location)
        {
            if (location.Directory is not { IsRemote: true })
            {
                if (_remoteNaming is not null) _localNamingFromTitle = true;
                if (_localNamingFromTitle && location.Directory is { } local) LocalNamingDirectory = local;
                _remoteNaming = null;
            }
            else if (_remoteNaming is not { Structured: true } current || current.Location.Host != location.Host)
            {
                _remoteNaming = (location, false);
            }
        }
        if (_restoredTitle is not null && ReportedTitle is { } report &&
            !string.Equals(Path.GetFileName(report), LaunchTitle, StringComparison.OrdinalIgnoreCase))
        {
            _restoredTitle = null;
        }
        if (Window is TerminalWindow owner) { owner.PaneTitleChanged(this); }
    }

    internal override void ProgramStatusChanged()
    {
        if (Window is TerminalWindow owner) { owner.PaneTitleChanged(this); }
    }

    internal override void FocusNotificationSource()
    {
        if (Window is TerminalWindow owner) { owner.FocusNoticePane(this); }
        else { base.FocusNotificationSource(); }
    }

    internal override void FocusTerminal()
    {
        if (Window is TerminalWindow owner) { owner.FocusPane(this); }
        else { base.FocusTerminal(); }
    }

    internal override bool ReserveContextMenuKey => true;

    internal override bool RouteTerminalKey(KeyEventArgs key)
    {
        if (Window is not TerminalWindow owner) { return false; }
        if (ExitCode is not null && key is { Key: Key.Enter or Key.NumpadEnter, Modifiers: KeyModifiers.None })
        {
            if (!key.IsRepeat) { owner.RetirePane(this); }
            return true;
        }
        return owner.Route(this, key);
    }

    internal override Shortcut? FindShortcut(int direction) => CurrentActions.Hint(
        direction < 0 ? TerminalAction.FindPrevious : TerminalAction.FindNext);

    internal TerminalActions CurrentActions { get; set; }
    internal DirectoryTabNames CurrentTabNames { get; set; }
    internal TabNameDirectory? LaunchTabDirectory { get; }

    internal override void FocusEntered()
    {
        base.FocusEntered();
        if (Window is TerminalWindow owner) owner.RecordPaneTitleFocus(this);
    }

    internal override bool RouteFindKey(KeyEventArgs key) =>
        Window is TerminalWindow owner && owner.RouteFindCommand(this, key);

    internal override void CloseFind()
    {
        if (Window is TerminalWindow owner) { owner.CloseFind(); }
        else { base.CloseFind(); }
    }

    internal void SetLinkDirectory(string? path) => Screen.OutputDirectory = path;

    Uri? ITerminalLinkHandler.ResolveFile(string path) => ResolveFile(path, Screen.OutputDirectory)?.Uri;

    TerminalFileTarget? ITerminalOutputFileLinkHandler.ResolveFile(string path, string? outputDirectory) =>
        ResolveFile(path, outputDirectory);

    private static TerminalFileTarget? ResolveFile(string path, string? outputDirectory)
    {
        if (OpenableFile(path, outputDirectory) is { } direct) { return new(direct); }
        var source = DiagnosticPath(path, out int line, out int? column);
        return line > 0 && OpenableFile(source.ToString(), outputDirectory) is { } file
            ? new(file, line, column) : null;
    }

    private static ReadOnlySpan<char> DiagnosticPath(ReadOnlySpan<char> token, out int line, out int? column)
    {
        line = 0;
        column = null;
        var path = !token.IsEmpty && token[^1] == ':' ? token[..^1] : token;
        if (!path.IsEmpty && path[^1] == ')')
        {
            int open = path.LastIndexOf('(');
            if (open <= 0) { return token; }
            var location = path[(open + 1)..^1];
            int comma = location.IndexOf(',');
            if (comma < 0) { return SourceNumber(location, out line) ? path[..open] : token; }
            if (!SourceNumber(location[(comma + 1)..], out int character) || !SourceNumber(location[..comma], out line))
            {
                return token;
            }
            column = character;
            return path[..open];
        }

        int suffix = path.LastIndexOf(':');
        if (suffix <= 0 || !SourceNumber(path[(suffix + 1)..], out line)) { return token; }
        path = path[..suffix];
        int preceding = path.LastIndexOf(':');
        if (preceding <= 0 || !SourceNumber(path[(preceding + 1)..], out int row)) { return path; }
        column = line;
        line = row;
        return path[..preceding];
    }

    private static bool SourceNumber(ReadOnlySpan<char> value, out int number) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out number) && number > 0;

    private static Uri? OpenableFile(string path, string? outputDirectory)
    {
        if (path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            !OperatingSystem.IsWindows() && path.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        if (OperatingSystem.IsWindows() && path.Length >= 4 && path[0] == '/' &&
            char.IsAsciiLetter(path[1]) && path[2] == ':' && path[3] is '/' or '\\')
        {
            path = path[1..];
        }

        try
        {
            bool absolute = Path.IsPathFullyQualified(path);
            if (!absolute && (Path.IsPathRooted(path) || outputDirectory is null)) { return null; }
            string resolved = absolute ? Path.GetFullPath(path) : Path.GetFullPath(path, outputDirectory!);
            if (!File.Exists(resolved) || !Uri.TryCreate(resolved, UriKind.Absolute, out var uri) || uri.IsUnc)
            {
                return null;
            }
            return uri;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    async ValueTask ITerminalLinkHandler.OpenLinkAsync(Uri uri)
    {
        if (Window is TerminalWindow owner) { _ = await owner.Application.OpenUrlAsync(uri); }
    }

    async ValueTask ITerminalOutputFileLinkHandler.OpenFileAsync(TerminalFileTarget target)
    {
        if (Window is not TerminalWindow owner) { return; }
        if (OperatingSystem.IsLinux() && Platform.Unix.LinuxDiagnosticEditor.TryOpen(target)) { return; }
        var opened = await owner.Application.OpenUrlAsync(target.Uri);
        if (!opened.IsSuccess)
        {
            ShowFeedback("Could not open the file.");
        }
        else if (target.Line is not null)
        {
            ShowFeedback("Opened the file. This editor route does not accept a line or column.");
        }
    }

    internal override RectangleF ArrangeTerminalArea(SizeF size) => ArrangePaneContent(size);
    internal override bool FitWholeCells => true;
    internal override bool PreserveLiveOriginOnWidthChange => _session?.UsesConptyResizeOrigin == true;
    protected override bool UsesStockGridPainter => true;

    internal ValueTask Paste() => PasteAsync();

    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        if (window is TerminalWindow owner)
        {
            Bell += RingBell;
            if (HasRunningCommand) { StartProgramTextTracking(owner.Application); }
            if (_session is null)
            {
                if (!Reconnecting && (_savedExternal || _savedElevation))
                {
                    owner.Application.Dispatcher.Post(() => OfferSavedAction(owner));
                }
                else { owner.Application.Dispatcher.Post(Start); }
            }
        }
    }

    protected override void ArrangeCore(SizeF size)
    {
        RefreshPrimaryFont();
        base.ArrangeCore(size);
        ArrangeZoomLabel(size);
        ArrangeFeedback(size);
    }

    protected override void OnPaint(in PaintContext context)
    {
        if (Paused) { return; }
        try
        {
            RefreshPrimaryFont();
            base.OnPaint(context);
            if (RefreshPrimaryFont()) { Invalidate(Affects.Paint); }
        }
        catch (Exception failure) when (TerminalFaults.Current is { } faults)
        {
            PauseAfterPaint(faults, failure);
        }
    }

    private bool RefreshPrimaryFont()
    {
        if (Surface?.Host is null || Window is not TerminalWindow owner) { return false; }
        var fonts = owner.Application.Fonts;
        if (_fontRevision == fonts.ValidationRevision) { return false; }
        string family = TerminalFont.ResolveFamily(fonts, _profile.FontFamily, _profile.FontSize);
        bool changed = GridFont.Family != family;
        UseFontFamily(family);
        _fontRevision = fonts.ValidationRevision;
        return changed;
    }

    protected override void OnDetached(Window window)
    {
        if (ServiceOwnsLifetime && _startupTask is null) LaunchResult.TrySetResult("The view closed before its session started.");
        Bell -= RingBell;
        ClearZoomLabel();
        HideFeedback();
        base.OnDetached(window);
    }

    private ValueTask RingBell(object sender, EventArgs args)
    {
        if (Window is TerminalWindow owner) { TerminalBell.Ring(owner.Application); }
        return default;
    }

    private void OfferSavedAction(TerminalWindow owner)
    {
        if (Window != owner || IsDisposingOrDisposed) { return; }
        if (_savedElevation)
        {
            ShowSessionAction("The elevated shell ended with its window. Retry starts a new administrator shell.", "Retry elevation",
                () => owner.ResumeElevatedPane(this));
            LaunchResult.TrySetResult(null);
        }
        else if (_savedExternal)
        {
            ShowSessionAction("Saved output. The previous command has ended.", "Start a shell", () =>
            {
                _savedExternal = false;
                IsElevated = false;
                ClearSessionAction();
                owner.PaneTitleChanged(this);
                owner.FocusPane(this);
                return Start();
            });
            LaunchResult.TrySetResult(null);
        }
    }

    internal ValueTask StartRestoredElevation() => Start();

    private ValueTask Start()
    {
        if (Window is not TerminalWindow owner || _startupTask is not null || _retirement is not null) { return default; }
        if (HasRunningCommand) { StartProgramTextTracking(owner.Application); }
        _startupCancellation = new();
        return new ValueTask(_startupTask = StartAsync(owner, _startupCancellation));
    }

    private async Task StartAsync(TerminalWindow owner, CancellationTokenSource cancellation)
    {
        TerminalCommand? command = _command;
        try
        {
            int columns = Columns, rows = Rows;
            var delegated = _delegatedSession;
            _delegatedSession = null;
            var session = delegated;
            string? notice = StartupNotice;
            string? title = LaunchTitle;
            var recovery = TerminalFaults.Current?.Recovery;
            Platform.SessionLink? recovered = null;
            if (Reconnecting)
            {
                var link = await Platform.SessionLink.ConnectAsync(SessionId, null, cancellation.Token);
                recovered = link;
                session = new TerminalSession(link);
                if (link.History is { } rowsBefore) { LoadRetainedHistory(rowsBefore, showHistory: true); }
                link.ForgetHistory();
                notice = $"Reconnected to the running shell. See SoloTerm crash reports in {TerminalFaults.DirectoryPath}";
                _savedExternal = false;
            }
            if (session is null)
            {
                if (command is null)
                {
                    var resolved = await TerminalShells.ResolveAsync(_profile, cancellation.Token, owner.HistoryPathFor(this));
                    command = resolved.Command;
                    title = resolved.Title;
                    if (resolved.Notice is { } shellNotice)
                    {
                        notice = notice is null ? shellNotice : $"{notice} {shellNotice}";
                    }
                }
                cancellation.Token.ThrowIfCancellationRequested();
                if (recovery is not null)
                {
                    var request = new Platform.ShellRequest(command, _profile.WorkingDirectory, columns, rows, recovery);
                    session = new TerminalSession(await Platform.SessionLink.ConnectAsync(SessionId, request, cancellation.Token));
                }
                else
                {
                    session = await TerminalSession.StartAsync(command, _profile.WorkingDirectory, columns, rows, cancellation.Token);
                }
            }
            if (cancellation.IsCancellationRequested) { await session.DisposeAsync(); }
            else
            {
                _session = session;
                ShellKind = Reconnecting ? "reconnected" : ClassifyShell(command?.Executable);
                if (LaunchTitle != title)
                {
                    LaunchTitle = title;
                    owner.PaneTitleChanged(this);
                }
                if (command is { ReportsCommandEnd: true }) { UseCommandEndForShellActivity(); }
                if (command is { ReportsPowerShellUnc: true }) { ReportsPowerShellUnc = true; }
                Transport = session;
                BindKeyboardFlagCeiling(session.KeyboardFlagCeiling);
                if (recovered is not null) { RestoreModes(recovered.Modes); }
                LaunchResult.TrySetResult(null);
                session.StartReading(owner.Application, this, OnTransportFailure, OnShellExit, OnLeaderExit);
                owner.RememberStartedPane();
                await SendEarlyInput(session);
                if (Reconnecting || delegated is not null || Columns != columns || Rows != rows)
                {
                    if (recovered?.Modes.Alternate == true)
                    {
                        // Ask the running program for a fresh screen. Never send input to provoke a redraw.
                        await session.ResizeAsync(Columns + 1, Rows + 1);
                        if (OperatingSystem.IsWindows())
                        {
                            // ConPTY merges successive buffer-size events before the client sees them.
                            await Task.Delay(80, cancellation.Token);
                        }
                    }
                    await session.ResizeAsync(Columns, Rows);
                }
                if (notice is not null) { SetStatus(notice); }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception failure) when (TerminalFaults.Current is not null ||
            failure is IOException or UnauthorizedAccessException or TimeoutException or System.Runtime.InteropServices.ExternalException)
        {
            RefuseLaunch(owner, command, failure);
        }
        finally
        {
            _startupCancellation = null;
            _earlyInput = null;
            cancellation.Dispose();
        }
    }

    private void OnLeaderExit(TerminalSession session)
    {
        if (!ReferenceEquals(session, _session)) { return; }
        _leaderExited = true;
        SetBusy(false);
    }

    private void OnTransportFailure(TerminalSession session, IOException failure)
    {
        if (!ReferenceEquals(session, _session)) { return; }
        _transportFailed = true;
        ExitCode = session.KnownLeaderExitCode;
        if (session.RetireWithConsole && Window is TerminalWindow owner && !ServiceOwnsLifetime)
        {
            owner.RetirePane(this);
            return;
        }
        _ = Stop();
        string process = _tracksOriginalClient ? "Command" : "Shell";
        string exit = ExitCode is { } code ? $"{process} exited ({code}). " : "";
        ShowStatus($"{exit}Terminal transport failed. {failure.Message}", canDismiss: true);
    }

    private void OnShellExit(TerminalSession session, int code)
    {
        if (!ReferenceEquals(session, _session)) { return; }
        ExitCode = code;
        OnLeaderExit(session);
        if (!ServiceOwnsLifetime && Window is TerminalWindow owner &&
            _command is not { Hold: true } && (session.RetireWithConsole || _profile.ExitBehavior == TerminalExitBehavior.AlwaysClose ||
            (_profile.ExitBehavior == TerminalExitBehavior.CloseOnSuccess && code == 0)))
        {
            owner.RetirePane(this);
            return;
        }
        string process = _tracksOriginalClient ? "Command" : "Shell";
        _ = Stop();
        ShowStatus($"{process} exited ({code})", canDismiss: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _ = Stop();
            _paneMenu?.Dispose();
        }
        base.Dispose(disposing);
    }

    internal Task Stop()
    {
        if (_retirement is not null) { return _retirement; }
        var session = _session ?? _delegatedSession;
        _session = null;
        _delegatedSession = null;
        SetBusy(false);
        ClearTransport();
        LaunchResult.TrySetResult("The terminal pane closed during startup.");
        _startupCancellation?.Cancel();
        return _retirement = session is null ? _startupTask ?? Task.CompletedTask : session.DisposeAsync().AsTask();
    }

}
