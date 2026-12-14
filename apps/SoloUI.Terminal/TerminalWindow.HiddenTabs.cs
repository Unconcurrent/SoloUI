using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private readonly Dictionary<TabPage, OffscreenContent> _hiddenTabs = [];
    private Button? _hiddenTabButton;
    private Menu? _hiddenTabMenu;
    private readonly Dictionary<TabPage, MenuItem> _hiddenEntries = [];

    private IEnumerable<TabPage> OwnedTabs => _tabs.Pages.Concat(_hiddenTabs.Keys);
    private bool OwnsTab(TabPage page) => page.Parent == _tabs || _hiddenTabs.ContainsKey(page);
    internal bool IsTabHidden(TabPage page) => _hiddenTabs.ContainsKey(page);

    internal bool HideTab(TabPage page)
    {
        if (_closing) return false;
        if (!OwnsTab(page))
        {
            if (!ExtractOwnedDock(page)) return false;
            PresentHiddenTab(page);
            RefreshExtensionActivity();
            RequestSessionCheckpoint();
            return true;
        }
        if (IsTabHidden(page)) return true;
        bool selected = page == _tabs.SelectedPage;
        if (_searchTarget is { } searching && page.Content is { } content && InView(searching, content))
            HideSearch(restoreFocus: false);
        _tabs.Pages.Remove(page);
        PresentHiddenTab(page);
        RefreshExtensionActivity();
        RefreshHeaderTitles();
        if (selected) FocusSelected();
        RequestSessionCheckpoint();
        return true;
    }

    private void PresentHiddenTab(TabPage page)
    {
        page.Visible = true;
        _hiddenTabs.Add(page, CreateOffscreenContent(page, _tabs));
        RefreshHiddenCount();
    }

    internal bool ShowTab(TabPage page, bool select = false)
    {
        if (_closing || !OwnsTab(page)) return false;
        if (_hiddenTabs.Remove(page, out var presentation))
        {
            presentation.Dispose();
            var selected = _tabs.SelectedPage;
            _tabs.Pages.Add(page);
            // Adding the first visible tab normally selects it. Script Show makes no focus or selection request.
            if (!select) _tabs.Select(selected);
            RefreshHiddenCount();
            RefreshHeaderTitles();
            RefreshExtensionActivity();
            RequestSessionCheckpoint();
        }
        if (select) Select(_tabs.Pages.IndexOf(page));
        return true;
    }

    internal TabPage CreateAutomationTab(string? title, ScriptServiceLaunch? launch, bool hidden,
        Action<TerminalView>? ownPane = null)
    {
        var source = SettingsPane();
        var profile = (source?.Profile ?? _profile) with { WorkingDirectory = launch?.Directory ?? InheritedDirectory(source) };
        var command = launch is null ? null : new TerminalCommand(launch.Executable, launch.Arguments ?? [], Hold: true);
        var pane = NewPane(source, new TerminalLaunch(profile, null, title, command),
            startup: new(TaskCreationOptions.RunContinuationsAsynchronously));
        var page = NewTabHeader(pane, title, default);
        pane.AutomationOwner = ownPane ?? (static _ => { });
        ownPane?.Invoke(pane);
        page.Content = pane;
        if (hidden) PresentHiddenTab(page);
        else
        {
            _tabs.Pages.Add(page);
            Select(_tabs.Pages.Count - 1);
        }
        RefreshPageTitle(page, added: true);
        return page;
    }

    internal bool CloseAutomationTab(TabPage page)
    {
        if (OwnsTab(page)) CloseTab(page);
        else
        {
            if (!ExtractOwnedDock(page)) return false;
            ReleaseTab(page);
            RequestSessionCheckpoint();
        }
        return true;
    }

    internal Task RetireAutomationTabAsync(TabPage page)
    {
        CloseAutomationTab(page);
        return Task.WhenAll(_retiredTabs);
    }

    private bool ExtractOwnedDock(TabPage page)
    {
        var split = DockedGroups().FirstOrDefault(group => group.Header == page);
        if (split is null || ReadPaneMove(split) is not { } move) return false;
        var moving = move.Content;
        var owner = move.Owner;
        var focus = FocusedControl;
        bool hidingFocus = InView(focus, moving);
        if (_searchTarget is { } searching && InView(searching, moving)) HideSearch(restoreFocus: false);
        _ = ExtractPaneMove(move);
        page.Content = moving;
        page.Visible = true;
        RefreshPageTitle(owner);
        RefreshSelectedTabChrome();
        if (owner == _tabs.SelectedPage)
        {
            if (hidingFocus) FocusSelected();
            else if (focus is { CanTakeInput: true }) _ = focus.Focus();
        }
        return true;
    }

    private Button CreateHiddenTabButton()
    {
        var button = new HiddenTabsButton(this)
        {
            Visible = false,
            Style = ButtonStyle.Ghost,
            PointerFocusable = false,
            ToolTipText = "Hidden tabs: show or close a running tab",
        };
        return _hiddenTabButton = button;
    }

    private ValueTask ToggleHiddenMenu(Button button, InvocationContext invocation)
    {
        if (_hiddenTabMenu is not { } menu) return default;
        var result = menu.Toggle(invocation, button);
        return result.IsSuccess ? default : Application.ReportBuiltInFailureAsync(button, result.Error);
    }

    private sealed class HiddenTabsButton(TerminalWindow owner) : Button
    {
        internal override bool UsesDefaultTouchActivation => false;
        protected override Color DefaultForeColor(Theme theme) =>
            Window?.MergedBreezeCaptionColors?.Foreground ?? base.DefaultForeColor(theme);

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button != PointerButton.Left) return base.OnPointerDown(e);
            // Native popup grabs consume the press's live provider authority.
            e.Handled = true;
            return Toggle(e.Invocation);
        }

        protected override ValueTask OnClick(ActivationEventArgs e) => Toggle(e.Invocation);
        protected override void OnTouchGesture(in TouchGesture gesture) => RunTouchCommand(in gesture, Toggle);
        private ValueTask Toggle(InvocationContext invocation) => owner.ToggleHiddenMenu(this, invocation);
    }

    private MenuItem CreateHiddenEntry(TabPage page)
    {
        var show = new MenuItem("Show");
        show.Click += (_, _) => { ShowTab(page, select: true); return default; };
        var close = new MenuItem("Close");
        close.Click += async (_, _) =>
        {
            var args = new TabClosingEventArgs(page);
            await ConfirmTabClose(_tabs, args);
            if (!args.Cancel && IsTabHidden(page)) CloseTab(page);
        };
        return new MenuItem(page.Text.Replace("&", "&&", StringComparison.Ordinal))
        {
            Submenu = new Menu { Controls = [show, close] },
        };
    }

    private void RefreshHiddenCount()
    {
        if (_hiddenTabButton is not { } button) return;
        button.Text = _hiddenTabs.Count.ToString(CultureInfo.InvariantCulture);
        button.Visible = _hiddenTabs.Count != 0;
        var menu = _hiddenTabMenu ??= new Menu();
        foreach (var (page, entry) in _hiddenEntries.ToArray())
        {
            if (_hiddenTabs.ContainsKey(page)) continue;
            _hiddenEntries.Remove(page);
            menu.Controls.Remove(entry);
            entry.Dispose();
        }
        foreach (var page in _hiddenTabs.Keys)
        {
            if (_hiddenEntries.ContainsKey(page)) continue;
            var entry = CreateHiddenEntry(page);
            _hiddenEntries.Add(page, entry);
            menu.Controls.Add(entry);
        }
        if (_hiddenTabs.Count == 0) menu.Close();
    }

    private Menu CreateTabMenu(TabPage page)
    {
        var menu = CreateTabNameMenu(page) ?? new Menu();
        var hide = new MenuItem("Hide");
        hide.Click += (_, _) => { HideTab(page); return default; };
        menu.Controls.Insert(Math.Min(1, menu.Controls.Count), hide);
        return menu;
    }

    private void RefreshHiddenTitle(TabPage page)
    {
        if (_hiddenEntries.TryGetValue(page, out var entry))
            entry.Text = page.Text.Replace("&", "&&", StringComparison.Ordinal);
    }

    private void ReleaseHiddenTabs()
    {
        var failures = default(CleanupFailures);
        var hidden = _hiddenTabs.ToArray();
        _hiddenTabs.Clear();
        foreach (var (page, presentation) in hidden)
        {
            failures.Capture(presentation, static current => current.Dispose());
            failures.Capture((Window: this, Page: page), static current => current.Window.ReleaseTab(current.Page));
        }
        if (_hiddenTabMenu is { } menu) failures.Capture(menu, static current => current.Dispose());
        _hiddenTabMenu = null;
        _hiddenTabButton = null;
        _hiddenEntries.Clear();
        failures.ThrowIfAny();
    }
}
