using SoloUI.Controls;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private TerminalExtensions? _viewExtensions;
    private MenuItem? _extensionMenu;
    private WeakReference<TerminalView>? _lastTerminal;

    private TerminalView? LastTerminal => _lastTerminal is not null && _lastTerminal.TryGetTarget(out var terminal) &&
        !terminal.IsDisposingOrDisposed && terminal.Window == this ? terminal : null;

    private void AddExtensionMenu(Menu menu)
    {
        if (!ExtensionRuntime.IsSupported) return;
        _viewExtensions = TerminalExtensions.For(Application);
        _extensionMenu = new MenuItem("Extension views");
        menu.Controls.Insert(menu.Controls.Count - 1, _extensionMenu);
        _viewExtensions.Changed += RefreshExtensionTabs;
        RefreshExtensionTabs();
    }

    private void RefreshExtensionTabs()
    {
        if (_closing || _viewExtensions is null || _extensionMenu is null) return;
        var entries = _viewExtensions.Loaded.SelectMany(extension =>
            extension.Tabs.Select(tab => (Extension: extension, Tab: tab))).ToArray();
        var oldMenu = _extensionMenu.Submenu;
        var submenu = new Menu();
        foreach (var (extension, tab) in entries)
        {
            var item = new MenuItem(tab.Title);
            item.Click += (_, _) =>
            {
                OpenExtensionTab(extension, tab);
                return default;
            };
            submenu.Controls.Add(item);
        }
        _extensionMenu.Submenu = submenu;
        _extensionMenu.Visible = submenu.Controls.Count != 0;
        oldMenu?.Dispose();

        foreach (var page in OwnedTabs.ToArray())
        {
            if (ReadAuthoredView(page) is not { } view) continue;
            var successor = entries.FirstOrDefault(entry => entry.Tab.Id == view.Contribution!.Id &&
                TerminalExtensions.PackagePaths.Equals(entry.Extension.Path, view.Extension!.Path));
            if (successor.Extension is null) { CloseTab(page); continue; }
            if (view.Extension!.Runtime == successor.Extension.Runtime) continue;
            ReleaseExtensionTab(page);
            MountExtensionTab(page, successor.Extension, successor.Tab);
        }
    }

    private void OpenActivatedTabs(LoadedExtension extension)
    {
        foreach (var tab in extension.Tabs)
            if (tab.OpenOnEnable) OpenExtensionTab(extension, tab);
    }

    private void OpenExtensionTab(LoadedExtension extension, ExtensionTabContribution contribution)
    {
        if (!CanInspect || _viewExtensions?.Loaded.Any(active => active.Runtime == extension.Runtime) != true) return;
        foreach (var page in OwnedTabs)
        {
            if (ReadAuthoredView(page) is not { } view || view.Contribution!.Id != contribution.Id ||
                !TerminalExtensions.PackagePaths.Equals(view.Extension!.Path, extension.Path)) continue;
            ShowTab(page, select: true);
            return;
        }

        var added = new TabPage { Text = contribution.Title, CanClose = true };
        _tabs.Pages.Add(added);
        MountExtensionTab(added, extension, contribution);
        Select(_tabs.Pages.Count - 1);
    }

    private void MountExtensionTab(TabPage page, LoadedExtension extension, ExtensionTabContribution contribution)
    {
        var view = new ExtensionView(extension, contribution, InheritedDirectory(SettingsPane()), ScriptWindowId,
            Application.Dispatcher, ReadTabId(page));
        _tabStates.GetOrCreateValue(page).Authored = view;
        page.Content = view.Content;
        page.Text = contribution.Title;
        RefreshExtensionActivity();
        RefreshHeaderTitles();
        if (_tabs.SelectedPage == page) RefreshWindowTitle();
        Application.Dispatcher.Post(async () =>
        {
            await view.OpenAsync();
            if (_tabs.SelectedPage == page && ReadAuthoredView(page) == view) FocusSelected();
        });
    }

    private void RefreshExtensionActivity()
    {
        foreach (var page in OwnedTabs)
            ReadAuthoredView(page)?.SetActive(!_closing && IsActive && !IsModalBlocked && page == _tabs.SelectedPage);
    }

    private bool HasSelectedPageFocus(Control? focus) =>
        _tabs.SelectedPage?.Content is { } root && InView(focus, root);

    private static bool InView(Control? focus, Control root)
    {
        for (var current = focus; current is not null; current = current.Parent)
            if (current == root) return true;
        return false;
    }

    private ExtensionView? ReadAuthoredView(TabPage page) =>
        _tabStates.TryGetValue(page, out var state) ? state.Authored : null;

    private void ReleaseExtensionTab(TabPage page)
    {
        if (!_tabStates.TryGetValue(page, out var state) || state.Authored is not { } view) return;
        state.Authored = null;
        RememberRetirement(view.DisposeAsync().AsTask());
    }

    private void ReleaseExtensionViews()
    {
        if (_viewExtensions is not null) _viewExtensions.Changed -= RefreshExtensionTabs;
        _viewExtensions = null;
        foreach (var page in OwnedTabs) ReleaseExtensionTab(page);
    }
}
