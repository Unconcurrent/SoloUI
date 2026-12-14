using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private bool _confirmingClose;

    private static bool ClosingEndsBusyWork(TabPage page) => page.Content is { } root &&
        Panes(root).Any(pane => !pane.ServiceOwnsLifetime && pane.HasRunningCommand);

    private async ValueTask ConfirmTabClose(object sender, TabClosingEventArgs args)
    {
        if (_closing || _confirmingClose || !args.Page.CanClose)
        {
            args.Cancel = true;
            return;
        }
        if (!ClosingEndsBusyWork(args.Page) || await ConfirmRunningWork(CloseScope.Tab)) { return; }
        args.Cancel = true;
        if (FocusedControl is TabStrip) { FocusSelected(); }
    }

    private async ValueTask ConfirmWindowClose(object sender, ClosingEventArgs args)
    {
        if (OwnedTabs.Any() && (_confirmingClose ||
            OwnedTabs.Any(ClosingEndsBusyWork) && !await ConfirmRunningWork(CloseScope.Window)))
        {
            args.Cancel = true;
            return;
        }
        _closing = true;
        ReleaseExtensionViews();
        SaveDesktopPlacement();
        await CheckpointSessionAsync();
        if (_checkpoint is { IsCompleted: false } pending) { await pending; }
        var stopping = OwnedTabs.Select(page => RetirePanes(page));
        await Task.WhenAll(stopping.Concat(_retiredTabs).Append(StopElevationAsync().AsTask()));
        if (ApplicationUpdates.Current is { } updates && Application.Hosts.Select(host => host.Window)
            .OfType<TerminalWindow>().All(window => window._closing))
        {
            await updates.PrepareWindowExitAsync();
        }
    }

    private void ClosePane(TerminalView pane)
    {
        if (Host is not { } showing || OwningTitlePage(pane) is not { } page || _closing || _confirmingClose) { return; }
        int attachment = pane.Attachment;
        Application.Dispatcher.Post(async () =>
        {
            if (!StillOwnsPane() || _closing || _confirmingClose) { return; }
            if (pane.HasRunningCommand && !pane.ServiceOwnsLifetime && !await ConfirmRunningWork(CloseScope.Pane)) { return; }
            if (StillOwnsPane() && !_closing) { RetirePane(pane); }
        });

        bool StillOwnsPane() => ReferenceEquals(Host, showing) && pane.Attachment == attachment && OwningTitlePage(pane) == page;
    }

    private enum CloseScope { Pane, Tab, Window }

    private async ValueTask<bool> ConfirmRunningWork(CloseScope scope)
    {
        _confirmingClose = true;
        try
        {
            var (title, message) = scope switch
            {
                CloseScope.Pane => ("Close pane?", "Closing this pane will end its running command."),
                CloseScope.Tab => ("Close tab?", "Closing this tab will end its running commands."),
                _ => ("Close window?", "Closing this window will end its running commands."),
            };
            var result = await MessageDialog.ShowAsync(this, message,
                new() { Title = title, Buttons = MessageDialogButtons.YesNo, Icon = MessageDialogIcon.Warning }, preferCancel: true);
            return result.IsSuccess && result.Value == DialogResult.Yes;
        }
        finally { _confirmingClose = false; }
    }
}
