using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Session;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow : Window
{
    private readonly TerminalProfile _profile;
    private readonly string? _configPath;
    private readonly string? _userConfigPath;
    private readonly bool _hasLaunch;
    private const KeyModifiers _ctrlAlt = KeyModifiers.Control | KeyModifiers.Alt;
    private readonly TabView _tabs;
    private TabPage? _observedSelection;
    private TerminalView? _searchTarget;
    private readonly List<Task> _retiredTabs = [];
    private bool _closing;

    internal TerminalWindow(Application application, TerminalProfile? profile = null, TerminalLaunch? launch = null,
        TerminalSession? delegatedSession = null, SessionWorkspace? workspace = null, SessionGroup? session = null,
        TerminalView? servicePane = null, string? serviceTitle = null)
    {
        _workspace = workspace;
        _sessionGroup = session;
        Application = application;
        _profile = profile ?? new TerminalProfile();
        if (launch?.Startup is { } initialStartup)
        {
            ShowWithoutActivation = initialStartup.KeepBackground;
            if (initialStartup.Minimized) State = WindowState.Minimized;
        }
        _windowActions = _profile.Actions;
        Backdrop = _profile.Backdrop;
        _configPath = launch?.ConfigPath;
        _userConfigPath = launch?.UserConfigPath;
        _hasLaunch = launch is not null;
        bool macCaptionTabs = OperatingSystem.IsMacOS();
        bool windows = OperatingSystem.IsWindows();
        if (windows)
        {
            Theme = WindowsTerminalStyle.Theme;
            CaptionBackgroundGradient = WindowsTerminalStyle.CaptionGradient;
        }
        _tabs = new(separateCaption: true)
        {
            Dock = Edges.Fill,
            SelectionStripeFocus = HasSelectedPageFocus,
            HeaderActivated = FocusSelected,
            TabContextMenuFactory = CreateTabMenu,
            HeaderDocking = this,
            CompactHeaders = true,
            UseMacCaptionTabs = macCaptionTabs,
            HeaderAppearance = windows ? WindowsTerminalStyle.Headers : null,
            HeaderMinimumWidthScale = 1.5f,
            AdaptiveCaptionHeaders = true,
            ShowHeaderToolTips = false,
            TabListMenuBuilder = AddTabListMenuCommands,
        };
        CaptionContent = _tabs.CaptionHeader;
        MacWindowCycleGroup = "org.sologub.soloterm";
        PreferClientDecorations = OperatingSystem.IsLinux();
        MergedCaptionMinimumScale = _captionMinimumScale;
        if (PreferClientDecorations) { MinimumSize = new SizeF(400, 120); }
        ResolveCaptionHeight = FitTerminalBand;
        if (OperatingSystem.IsWindows()) { LaunchIdentity = InstalledWindowsLaunchIdentity(); }
        Icon = _terminalIcon;
        Size = new SizeF(860, 540);
        ReadDesktopPlacement(launch);
        NativeCaptionMinimumSize = new SizeF(400, 120);
        _tabs.TrailingContent = _dockChrome = new(this, CreateNewTabButton(), CreateHiddenTabButton());
        Controls.Add(_tabs);
        Closing += ConfirmWindowClose;
        ShowingRetired += ReleaseSessionGroups;
        ActivationChanged += (_, _) =>
        {
            RefreshExtensionActivity();
            if (IsActive) RefreshEditableProfiles();
            if (IsActive && Extensions.ExtensionRuntime.IsSupported) Extensions.TerminalExtensions.For(Application).RecordActivation();
            return default;
        };
        _tabs.TabClosing += ConfirmTabClose;
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            RefreshExtensionActivity();
            RefreshSelectedTabChrome();
            if (_observedSelection != _tabs.SelectedPage) HideSearch(restoreFocus: false);
            _observedSelection = _tabs.SelectedPage;
            RefreshShortcutHints();
            return default;
        };
        _tabs.EmptyStripDoubleClick += (_, _) =>
        {
            var source = FocusedPane(FocusedControl) ?? _searchTarget;
            if (source is null && _tabs.SelectedPage?.Content is { } root)
            {
                source = Panes(root).FirstOrDefault(pane => pane.Visible);
            }
            NewTab(source);
            return default;
        };
        _tabs.TabClosed += (_, args) =>
        {
            ReleaseTab(args.Page);
            AfterTabClosed();
            return default;
        };
        if (session is not null) { TrackDesktopSession(session); }
        if (servicePane is not null) AttachServicePane(serviceTitle!, servicePane);
        else if (!RestoreSession(launch)) { NewTab(launch: launch, delegatedSession: delegatedSession); }
        InitialStartup = CaptureInitialStartup();
        RefreshShortcutHints();
    }

    internal Application Application { get; }
    internal bool LaunchFailed { get; private set; }
    internal Task InitialStartup { get; }

    internal bool CanReceiveLaunch => !_closing && !IsModalBlocked &&
        Host is { IsRetiring: false } && OwnedTabs.Any();

    internal async ValueTask<(string? Failure, string? ActivationError)> AdmitLaunch(TerminalLaunch launch, string? activationToken,
        TerminalSession? delegated = null)
    {
        var startup = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool activate = launch.Startup?.KeepBackground != true;
        NewTab(launch: launch, delegatedSession: delegated, startup: startup, select: activate);
        string? activationError = null;
        if (activate)
        {
            var activation = activationToken is { Length: > 0 } && OperatingSystem.IsLinux()
                ? RequestDesktopActivation(activationToken) : await RequestActivationAsync();
            if (!activation.IsSuccess) activationError = activation.Error.Message;
        }
        return (await startup.Task, activationError);
    }

    internal void ReportLaunchFailure(string executable, Exception failure)
    {
        LaunchFailed = true;
        System.Console.Error.WriteLine($"Could not start '{executable}': {failure.Message}");
        Application.Exit();
    }

    internal bool Route(TerminalView pane, KeyEventArgs key)
    {
        if (pane.FindOverlay is { Visible: true } bar && bar.HandleKey(key, routeCommand: false)) { return true; }
        return DispatchShortcut(pane, key, ShortcutFocus.Terminal);
    }

    private void RunCommand(TerminalView? pane, KeyEventArgs key, TerminalAction action)
    {
        if (key.IsRepeat && action is TerminalAction.NewTab or TerminalAction.CloseTab or TerminalAction.NewWindow or
            TerminalAction.MovePaneToTab or TerminalAction.SplitRight or TerminalAction.SplitDown or TerminalAction.ZoomSplit or
            TerminalAction.FullScreen or
            TerminalAction.Settings or TerminalAction.CheckForUpdates or TerminalAction.ClosePane or TerminalAction.CloseWindow or
            TerminalAction.TabMenu or TerminalAction.TabList or TerminalAction.RenameTab or TerminalAction.AutomaticTabName)
        {
            return;
        }
        if (action == TerminalAction.TabMenu)
        {
            _ = _tabs.OpenSelectedTabContext(key.Invocation).AsTask();
            return;
        }
        if (action == TerminalAction.TabList)
        {
            _tabs.OpenTabListFromKey(key.Invocation);
            return;
        }
        Execute(pane, action);
    }

    private void Execute(TerminalView? pane, TerminalAction action)
    {
        switch (action)
        {
            case TerminalAction.NewTab: NewTab(pane); break;
            case TerminalAction.CloseTab: CloseTab(); break;
            case TerminalAction.CloseWindow: Application.Dispatcher.Post(async () => { await CloseAsync(); }); break;
            case TerminalAction.NewWindow: OpenWindow(pane); break;
            case TerminalAction.Settings: Application.Dispatcher.Post(ShowSettings); break;
            case TerminalAction.CheckForUpdates: Application.Dispatcher.Post(ShowUpdates); break;
            case TerminalAction.RenameTab when _tabs.SelectedPage is { } rename:
                Application.Dispatcher.Post(async () => { _ = await PromptTabNameAsync(rename); });
                break;
            case TerminalAction.AutomaticTabName when _tabs.SelectedPage is { } automatic:
                Application.Dispatcher.Post(() => ResetTabName(automatic));
                break;
            case TerminalAction.NextTab: CycleTab(1); break;
            case TerminalAction.PreviousTab: CycleTab(-1); break;
            case TerminalAction.MoveTabLeft: Reorder(-1); break;
            case TerminalAction.MoveTabRight: Reorder(1); break;
            case >= TerminalAction.Tab1 and <= TerminalAction.Tab8:
                if (action - TerminalAction.Tab1 < _tabs.Pages.Count) { Select(action - TerminalAction.Tab1); }
                break;
            case TerminalAction.LastTab: Select(_tabs.Pages.Count - 1); break;
            case TerminalAction.FullScreen: State = State == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen; break;
            default: if (pane is not null) ExecuteTerminal(pane, action); break;
        }
    }

    private void ExecuteTerminal(TerminalView pane, TerminalAction action)
    {
        switch (action)
        {
            case TerminalAction.MovePaneToTab: QueueMoveToTab(pane); break;
            case TerminalAction.ClosePane: ClosePane(pane); break;
            case TerminalAction.SplitRight: Split(pane, Orientation.Horizontal); break;
            case TerminalAction.SplitDown: Split(pane, Orientation.Vertical); break;
            case TerminalAction.FocusLeft: FocusDirection(pane, Key.Left); break;
            case TerminalAction.FocusRight: FocusDirection(pane, Key.Right); break;
            case TerminalAction.FocusUp: FocusDirection(pane, Key.Up); break;
            case TerminalAction.FocusDown: FocusDirection(pane, Key.Down); break;
            case TerminalAction.ZoomSplit: ZoomPane(pane); break;
            default: ExecuteView(pane, action); break;
        }
    }

    private void ExecuteView(TerminalView pane, TerminalAction action)
    {
        switch (action)
        {
            case TerminalAction.Copy: pane.Copy(); break;
            case TerminalAction.Paste: Application.Dispatcher.Post(pane.Paste); break;
            case TerminalAction.Search: ShowSearch(pane); break;
            case TerminalAction.FindNext: NavigateFind(pane, 1); break;
            case TerminalAction.FindPrevious: NavigateFind(pane, -1); break;
            case TerminalAction.ScrollPageUp: pane.ScrollPage(1); break;
            case TerminalAction.ScrollPageDown: pane.ScrollPage(-1); break;
            case TerminalAction.ScrollTop: pane.ScrollToBoundary(end: false); break;
            case TerminalAction.ScrollBottom: pane.ScrollToBoundary(end: true); break;
            case TerminalAction.IncreaseFont: pane.ZoomWithFeedback(1); break;
            case TerminalAction.DecreaseFont: pane.ZoomWithFeedback(-1); break;
            case TerminalAction.ResetFont: pane.ZoomWithFeedback(0); break;
            case TerminalAction.SelectText: pane.BeginKeySelection(); break;
        }
    }

    private void OpenWindow(TerminalView? pane)
    {
        var assembly = typeof(TerminalWindow).Assembly;
        if (Assembly.GetEntryAssembly() != assembly || Environment.ProcessPath is not { } executable)
        {
            OpenWindowInProcess(pane);
            return;
        }
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = InheritedDirectory(pane) ?? pane?.CallerDirectory ?? string.Empty,
        };
        string[] arguments = Environment.GetCommandLineArgs();
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(arguments[0]);
        }
        AppendNewWindowOptions(start.ArgumentList, pane);
        if (OperatingSystem.IsLinux() && (pane?.UserConfigPath ?? _userConfigPath) is { } userConfig)
        {
            // Restore the caller's XDG root without turning automatic lookup into an explicit FILE override.
            start.Environment["XDG_CONFIG_HOME"] = Path.GetDirectoryName(Path.GetDirectoryName(userConfig))!;
        }
        try { using var process = Process.Start(start); }
        catch (Win32Exception failure)
        {
            if (pane is not null) pane.SetStatus(failure.Message);
            else System.Console.Error.WriteLine(failure.Message);
        }
    }

    private void OpenWindowInProcess(TerminalView? pane)
    {
        if (!_hasLaunch)
        {
            var profile = pane is null ? _profile : pane.Profile with { WorkingDirectory = pane.LaunchDirectory };
            _ = new TerminalWindow(Application, profile).Show();
            return;
        }
        var arguments = new List<string>();
        AppendNewWindowOptions(arguments, pane);
        var launch = TerminalProfileLoader.ReadLaunch(arguments.ToArray(), System.Console.Error, pane?.UserConfigPath ?? _userConfigPath,
            InheritedDirectory(pane) ?? pane?.CallerDirectory);
        if (launch is not null)
        {
            _ = new TerminalWindow(Application, launch.Profile, launch).Show();
        }
    }

    private void AppendNewWindowOptions(ICollection<string> arguments, TerminalView? pane)
    {
        arguments.Add("--new-window");
        if ((pane is null ? _configPath : pane.ConfigPath) is { } config)
        {
            arguments.Add("--config");
            arguments.Add(config);
        }
        if ((pane is null ? _profile.WorkingDirectory : pane.LaunchDirectory) is { } directory)
        {
            arguments.Add("--directory");
            arguments.Add(directory);
        }
    }

    private void CycleTab(int step)
    {
        int count = _tabs.Pages.Count;
        if (count > 0) { Select((_tabs.SelectedIndex + step + count) % count); }
    }

    private void Select(int index)
    {
        if (index < 0) { return; }
        _tabs.SelectedIndex = index;
        HideSearch();
        FocusSelected();
    }

    private void FocusSelected() => Application.Dispatcher.Post(() =>
    {
        if (_tabs.SelectedPage is not { Content: { } root } page) { return; }
        var focus = FocusedControl;
        if (FocusedPane(focus) is { Visible: true } active && OwningTitlePage(active) == page)
        {
            FocusPane(active);
            return;
        }
        if (InView(focus, root)) return;
        var pane = _titles.TryGetValue(page, out var title) && title.Active.Visible && OwningTitlePage(title.Active) == page
            ? title.Active : Panes(root).FirstOrDefault(candidate => candidate.CanTakeInput);
        if (!FocusPane(pane)) _ = TreeOrder.FindFocusable(root, null, forward: true)?.Focus();
    });

    private void Reorder(int step)
    {
        int old = _tabs.SelectedIndex;
        int next = old + step;
        if (old >= 0 && next >= 0 && next < _tabs.Pages.Count) { _tabs.Pages.Move(old, next); }
    }

    private void Split(TerminalView pane, Orientation orientation)
    {
        if (_tabs.SelectedPage is not { Content: { } root } page) { return; }
        var place = FindSlot(root, pane, child => page.Content = child);
        if (place is null) { return; }
        ShowAll(root);
        var next = NewPane(pane);
        next.AutomationOwner = pane.AutomationOwner;
        next.AutomationOwner?.Invoke(next);
        place(null);
        place(new SplitView
        {
            Orientation = orientation,
            First = pane,
            Second = next,
            FixedPane = FixedPane.None,
            ShowFocusedPaneIndicator = true,
            UseOpaqueSplitter = true,
        });
        RefreshSelectedTabChrome();
        Application.Dispatcher.Post(() => FocusPane(next));
        RequestSessionCheckpoint();
    }

    private static Action<Control?>? FindSlot(Control current, Control pane, Action<Control?> install)
    {
        if (current == pane) { return install; }
        if (current is not SplitView split) { return null; }
        if (split.First is { } first && FindSlot(first, pane, value => split.First = value) is { } result) { return result; }
        return split.Second is { } second ? FindSlot(second, pane, value => split.Second = value) : null;
    }

    private void ZoomPane(TerminalView pane)
    {
        if (_tabs.SelectedPage?.Content is not SplitView root) { return; }
        if (Panes(root).Any(candidate => !candidate.Visible)) { ShowAll(root); }
        else { _ = KeepPane(root, pane); }
        RefreshSelectedTabChrome();
        FocusPane(pane);
    }

    private static bool KeepPane(Control current, TerminalView retained)
    {
        bool keep = current == retained;
        if (current is SplitView { First: { } first, Second: { } second })
        {
            keep = KeepPane(first, retained) | KeepPane(second, retained);
        }
        current.Visible = keep;
        return keep;
    }

    private static void ShowAll(Control current)
    {
        current.Visible = true;
        if (current is SplitView { First: { } first, Second: { } second })
        {
            ShowAll(first);
            ShowAll(second);
        }
    }

    private void FocusDirection(TerminalView pane, Key direction)
    {
        if (_tabs.SelectedPage?.Content is not { } root) { return; }
        bool horizontal = direction is Key.Left or Key.Right;
        int sign = direction is Key.Left or Key.Up ? -1 : 1;
        PointF start = Center(pane);
        TerminalView? best = null;
        float bestDistance = float.PositiveInfinity;
        foreach (var candidate in Panes(root))
        {
            if (candidate == pane || !candidate.Visible) { continue; }
            var point = Center(candidate);
            float main = (horizontal ? point.X - start.X : point.Y - start.Y) * sign;
            if (main <= 0) { continue; }
            float cross = horizontal ? point.Y - start.Y : point.X - start.X;
            float distance = main * main + cross * cross;
            if (distance < bestDistance) { best = candidate; bestDistance = distance; }
        }
        FocusPane(best);
    }

    private static PointF Center(Control pane)
    {
        var point = new PointF(pane.Bounds.Width / 2, pane.Bounds.Height / 2);
        for (Control? control = pane; control?.Parent is not null; control = control.Parent)
        {
            point += new SizeF(control.Bounds.X, control.Bounds.Y);
        }
        return point;
    }

    private static TerminalView? FocusedPane(Control? control)
    {
        for (; control is not null; control = control.Parent)
        {
            if (control is TerminalView pane) { return pane; }
        }
        return null;
    }

    private static IEnumerable<TerminalView> Panes(Control root)
    {
        if (root is TerminalView pane) { yield return pane; yield break; }
        if (root is TerminalSlot slot)
        {
            if (slot.Pane is { } attached) yield return attached;
            yield break;
        }
        for (int index = 0; index < root.Children.Length; index++)
            foreach (var leaf in Panes(root.Children[index]))
                yield return leaf;
    }

    private void ShowSearch(TerminalView target, bool focus = true)
    {
        if (_searchTarget != target) { HideSearch(restoreFocus: false); }
        _searchTarget = target;
        RecordPaneTitleFocus(target);
        target.OpenFind(focus);
    }

    private void HideSearch(bool restoreFocus = true)
    {
        var target = _searchTarget;
        _searchTarget = null;
        target?.FindOverlay?.Hide();
        if (restoreFocus) { _ = FocusPane(target); }
    }

    internal void CloseFind() => HideSearch();

    private void NavigateFind(TerminalView target, int direction)
    {
        ShowSearch(target, focus: false);
        target.FindOverlay?.Navigate(direction);
    }

    internal bool RouteFindCommand(TerminalView target, KeyEventArgs key) =>
        DispatchShortcut(target, key, target.FindHasFocus() ? ShortcutFocus.Find : ShortcutFocus.Terminal);
}
