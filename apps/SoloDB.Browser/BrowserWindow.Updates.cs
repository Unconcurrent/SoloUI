using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private CancellationTokenSource? _updateChecks;

    private Panel BuildStatusBar(Application app, WindowsUpdates? updates)
    {
        static Panel StatusPanel(params Control[] contents) => new()
        {
            Dock = Edges.Bottom,
            Size = new(0, 30),
            Padding = new(10, 3),
            Controls = [.. contents]
        };
        if (updates == null) return StatusPanel(_status);

        var stop = _updateChecks = new CancellationTokenSource();
        var token = stop.Token;
        string? notice = null;
        string checkLabel = $"{updates.Current}  Check for updates";
        var button = new Button { Text = checkLabel, Dock = Edges.Right, Size = new(updates.AllUsers ? 286 : 235, 24) };
        button.ToolTipText = "Check for a newer version and download it for installation after the last window closes.";
        button.Click += async (_, _) => await Check(true);
        app.Dispatcher.Post(() => _ = Monitor());
        return StatusPanel(button, _status);

        async Task Monitor()
        {
            try
            {
                try
                {
                    notice = updates.PreviousAttempt();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SetStatus(error.Message); }
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
                do { await Check(false); }
                while (await timer.WaitForNextTickAsync(token));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { _updateChecks = null; stop.Dispose(); }
        }

        async Task Check(bool requested)
        {
            if (!button.Enabled || token.IsCancellationRequested) return;
            bool hadInstaller = updates.Ready != null;
            button.Enabled = false;
            button.Text = "Checking for updates…";
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                await updates.CheckAsync(percent => app.Dispatcher.Post(() =>
                {
                    if (!token.IsCancellationRequested && !button.Enabled) button.Text = $"Downloading update  {percent}%";
                }), timeout.Token);
                if (requested && updates.Ready == null)
                    SetStatus(hadInstaller ? "The installer is missing. No update is available." :
                        $"SoloDB Browser {updates.Current}  No newer release available.");
            }
            catch (Exception error) when (WindowsUpdates.IsUpdateError(error))
            {
                if (requested && !token.IsCancellationRequested && updates.Ready == null)
                    SetStatus((hadInstaller ? "Installer unavailable. " : "Update check failed. ") + error.Message);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    if (requested && updates.Ready is { } verified)
                    {
                        try
                        {
                            updates.RequestInstall();
                            SetStatus(updates.AllUsers
                                ? $"Version {verified} is ready. Close all windows and approve Windows elevation to update all users."
                                : $"Version {verified} is ready. Close all SoloDB Browser windows normally to install it.");
                        }
                        catch (Exception error) when (WindowsUpdates.IsUpdateError(error)) { SetStatus(error.Message); }
                    }
                    if (requested) notice = null;
                    button.Text = updates.Ready is not { } ready ? notice ?? checkLabel :
                        updates.NeedsRetry ? $"Retry {ready}  Administrator" :
                        updates.AllUsers ? $"Install {ready} on exit  Admin" : $"Install {ready} on exit";
                    button.Enabled = true;
                }
            }
        }
    }
}
