using System.Drawing;
using System.Runtime.InteropServices;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Platform;
using SoloUI.Terminal.Platform.Windows;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private static readonly Icon _privilegeIcon = Lucide.Get("shield");
    private static readonly Icon _reusablePrivilegeIcon = Lucide.Get("shield-check");
    private static bool SupportsElevatedTabs => OperatingSystem.IsWindows();
    private WindowsElevatedTabs? _elevation;
    private CancellationTokenSource? _elevationClosing;
    private MenuItem? _elevatedItem;
    private Task? _elevationRequest;

    private SplitButton CreateNewTabButton()
    {
        var newTab = new MenuItem("New tab");
        newTab.Click += (_, _) =>
        {
            NewTab(SettingsPane());
            return default;
        };
        var newWindow = new MenuItem("New window");
        newWindow.Click += (_, _) =>
        {
            OpenWindow(SettingsPane());
            return default;
        };
        var settings = new MenuItem("Settings") { Icon = Lucide.Get("settings") };
        settings.Click += (_, _) => ShowSettings();
        _shortcutMenuItems.Add(TerminalAction.NewTab, newTab);
        _shortcutMenuItems.Add(TerminalAction.NewWindow, newWindow);
        _shortcutMenuItems.Add(TerminalAction.Settings, settings);
        var menu = new Menu
        {
            Controls = [newTab, newWindow, new Separator(), settings],
            FollowsWindowBackdrop = OperatingSystem.IsMacOS(),
        };
        AddElevatedMenuAction(menu);
        AddExtensionMenu(menu);
        bool quietChrome = OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();
        var button = _newTabButton = new SplitButton
        {
            Icon = Lucide.Get("plus"),
            ToolTipText = "New tab",
            Size = new SizeF(76, 32),
            UsesWindowCaptionPalette = OperatingSystem.IsLinux(),
            UseIconOnlyHover = quietChrome,
            AnchorMenuToIcon = OperatingSystem.IsMacOS(),
            PointerFocusable = false,
            Menu = menu,
        };
        if (!button.UsesWindowCaptionPalette) { button.Style = quietChrome ? ButtonStyle.Ghost : ButtonStyle.Secondary; }
        button.Click += (_, _) =>
        {
            NewTab(SettingsPane());
            return default;
        };
        return button;
    }

    private void AddElevatedMenuAction(Menu menu)
    {
        if (!SupportsElevatedTabs) { return; }
        _elevatedItem = new MenuItem("New elevated tab");
        _elevatedItem.Click += (_, _) => RequestElevatedTab();
        menu.Controls.Insert(1, _elevatedItem);
    }

    private ValueTask RequestElevatedTab()
    {
        if (!SupportsElevatedTabs || _closing || _elevationRequest is { IsCompleted: false }) { return default; }

        EnsureElevation();
        _elevationRequest = StartElevatedTabAsync(_elevation!, _elevationClosing!.Token);
        return new ValueTask(_elevationRequest);
    }

    private void EnsureElevation()
    {
        if (_elevation is null)
        {
            _elevation = new WindowsElevatedTabs();
            _elevation.AvailabilityChanged += ElevationAvailabilityChanged;
            _elevationClosing = new CancellationTokenSource();
        }

    }

    internal async ValueTask OfferRestoredElevation()
    {
        var panes = _tabs.Pages.SelectMany(page => page.Content is { } root ? Panes(root) : []).ToArray();
        foreach (var pane in panes)
        {
            if (_closing) { return; }
            if (!pane.AwaitingSavedElevation) { continue; }
            if (!await ResumeElevatedPaneCore(pane)) { return; }
        }
    }

    internal async ValueTask ResumeElevatedPane(TerminalView pane) => _ = await ResumeElevatedPaneCore(pane);

    private async ValueTask<bool> ResumeElevatedPaneCore(TerminalView pane)
    {
        if (_closing || !pane.AwaitingSavedElevation || OwningTitlePage(pane) is null ||
            _elevationRequest is { IsCompleted: false }) { return false; }
        if (!SupportsElevatedTabs)
        {
            pane.ShowSessionAction("This platform cannot restore the saved elevated shell.", "Check again", () => ResumeElevatedPane(pane));
            return false;
        }
        EnsureElevation();
        var started = StartSavedElevationAsync(pane, _elevation!, _elevationClosing!.Token);
        _elevationRequest = started;
        return await started;
    }

    private async Task<bool> StartSavedElevationAsync(TerminalView pane, WindowsElevatedTabs elevation, CancellationToken cancellation)
    {
        try
        {
            var launch = await TerminalShells.ResolveAsync(pane.Profile, cancellation, HistoryPathFor(pane));
            int columns = pane.Columns > 0 ? pane.Columns : 80;
            int rows = pane.Rows > 0 ? pane.Rows : 24;
            var host = await elevation.StartAsync(launch.Command, pane.Profile.WorkingDirectory, columns, rows, cancellation);
            if (_closing || pane.IsDisposingOrDisposed || OwningTitlePage(pane) is null)
            {
                await host.DisposeAsync();
                return false;
            }
            if (launch.Command.ReportsCommandEnd) { pane.UseCommandEndForShellActivity(); }
            pane.ReportsPowerShellUnc = launch.Command.ReportsPowerShellUnc;
            pane.AcceptElevation(host, launch.Notice, launch.Title);
            await pane.StartRestoredElevation();
            if (_tabs.SelectedPage == OwningTitlePage(pane) && SettingsPane() == pane) { FocusPane(pane); }
            return true;
        }
        catch (ElevationCanceledException)
        {
            OfferRetry("Elevation canceled. The saved output is still available.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (OperationCanceledException) { OfferRetry("The elevated terminal helper did not respond."); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ExternalException)
        {
            OfferRetry("Could not restore the elevated shell. " + error.Message);
        }
        finally { UpdateElevationIndicator(); }
        return false;

        void OfferRetry(string message)
        {
            if (!_closing && !pane.IsDisposingOrDisposed && OwningTitlePage(pane) is not null)
            {
                pane.ShowSessionAction(message, "Retry elevation", () => ResumeElevatedPane(pane));
            }
        }
    }

    private async Task StartElevatedTabAsync(WindowsElevatedTabs elevation, CancellationToken cancellation)
    {
        var source = SettingsPane();
        var pane = NewPane(source);
        bool transferred = false;
        try
        {
            var launch = await TerminalShells.ResolveAsync(pane.Profile, cancellation, HistoryPathFor(pane));
            int columns = source is { Columns: > 0 } ? source.Columns : 80;
            int rows = source is { Rows: > 0 } ? source.Rows : 24;
            var host = await elevation.StartAsync(launch.Command, pane.Profile.WorkingDirectory, columns, rows, cancellation);
            if (launch.Command.ReportsCommandEnd) { pane.UseCommandEndForShellActivity(); }
            pane.ReportsPowerShellUnc = launch.Command.ReportsPowerShellUnc;
            pane.AcceptElevation(host, launch.Notice, launch.Title);
            if (_closing) { return; }
            AddTab(pane, null);
            transferred = true;
        }
        catch (ElevationCanceledException)
        {
            ReportElevationFailure(source, "Elevation canceled. No elevated tab was opened.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            ReportElevationFailure(source, "The elevated terminal helper did not respond.");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ExternalException)
        {
            ReportElevationFailure(source, $"Could not open an elevated tab. {failure.Message}");
        }
        finally
        {
            if (!transferred)
            {
                pane.Dispose();
                await pane.Stop();
            }
            UpdateElevationIndicator();
        }
    }

    private void ReportElevationFailure(TerminalView? source, string message)
    {
        if (_closing || (source ?? SettingsPane()) is not { IsDisposed: false } pane ||
            OwningTitlePage(pane) is not { } page) { return; }

        pane.ShowFeedback(message);
        if (page == _tabs.SelectedPage && SettingsPane() == pane) { FocusPane(pane); }
    }

    private void ElevationAvailabilityChanged()
    {
        try { Application.Dispatcher.Post(UpdateElevationIndicator); }
        catch (InvalidOperationException) { }
    }

    private void UpdateElevationIndicator()
    {
        if (_closing || _elevatedItem is not { IsDisposed: false } item) { return; }
        item.Icon = _elevation?.CanReuse == true ? _reusablePrivilegeIcon : null;
    }

    private async ValueTask StopElevationAsync()
    {
        if (_elevation is null || _elevationClosing is null) { return; }
        _elevation.AvailabilityChanged -= ElevationAvailabilityChanged;
        try
        {
            await _elevationClosing.CancelAsync();
            if (_elevationRequest is { } pending) { await pending; }
        }
        finally
        {
            await _elevation.DisposeAsync();
            _elevationClosing.Dispose();
        }
    }
}
