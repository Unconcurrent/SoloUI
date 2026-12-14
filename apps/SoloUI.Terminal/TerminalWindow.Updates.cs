using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private ValueTask ShowUpdates() => ShowUpdates(this);

    internal async ValueTask ShowUpdates(Window owner)
    {
        if (_closing) { return; }
        if (ApplicationUpdates.Current is not { } updates)
        {
            await MessageDialog.ShowAsync(owner, "Automatic updates are available in the standard installed version of SoloTerm.",
                new() { Title = "SoloTerm updates" });
            return;
        }
        if (updates.DialogOpen) { return; }
        updates.DialogOpen = true;
        using var dialog = new Dialog { Title = "SoloTerm updates", Size = new SizeF(480, 188) };
        var status = new Label { Name = "UpdateStatus", Wrapping = TextWrapping.Wrap };
        var action = new Button { Name = "UpdateAction", Style = ButtonStyle.Primary };
        var close = new Button { Text = "Close", Style = ButtonStyle.Secondary };
        UpdateState displayed = updates.State;
        dialog.CancelButton = close;
        close.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        action.Click += async (_, _) =>
        {
            if (displayed is { Phase: UpdatePhase.Ready, Version: { } version }) { await updates.CancelAsync(version); }
            else { await updates.CheckAsync(CancellationToken.None); }
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = Alignment.End,
            Spacing = 8,
            Controls = [close, action],
        };
        dialog.Controls.Add(new StackPanel { Dock = Edges.Fill, Padding = new(20), Spacing = 14, Controls = [status, buttons] });
        void Refresh()
        {
            if (dialog.IsDisposed) { return; }
            var state = updates.State;
            displayed = state;
            status.Text = state.Phase switch
            {
                UpdatePhase.Checking => "Checking for updates?",
                UpdatePhase.Downloading => $"Downloading and verifying SoloTerm {state.Version}?",
                UpdatePhase.Ready => $"SoloTerm {state.Version} is verified and staged. It will install at normal exit or restart. " +
                    "Keep working; close your terminals normally when ready. System installation may require authorization.",
                UpdatePhase.Applying => "The verified update is with the installer. It may be waiting for normal exit " +
                    "or system authorization. Your working terminals stay open.",
                UpdatePhase.Busy => "The update stage is temporarily unavailable. No staged update was cancelled. " +
                    "Refresh status to try again. Your working terminals stay open.",
                UpdatePhase.Current => $"SoloTerm {state.Version} is up to date.",
                UpdatePhase.Unavailable => "Open SoloTerm from its current installed launcher to check for updates. " +
                    "Your working sessions can stay open.",
                UpdatePhase.Failed => "Could not prepare the update. " + state.Error,
                _ => "Updates download automatically while SoloTerm is open.",
            };
            action.Text = state.Phase switch
            {
                UpdatePhase.Ready => "Cancel staged update",
                UpdatePhase.Applying or UpdatePhase.Busy => "Refresh status",
                _ => "Check now",
            };
            action.Enabled = state.Phase is not (UpdatePhase.Checking or UpdatePhase.Downloading);
        }
        void Changed() => Application.Dispatcher.Post(Refresh);
        updates.Changed += Changed;
        try
        {
            Refresh();
            var showing = dialog.ShowDialogAsync(owner);
            if (updates.State.Phase is UpdatePhase.Idle or UpdatePhase.Failed or UpdatePhase.Current
                or UpdatePhase.Applying or UpdatePhase.Busy)
            {
                _ = updates.CheckAsync(CancellationToken.None);
            }
            var closed = await showing;
            if (!closed.IsSuccess) { await Application.ReportBuiltInFailureAsync(this, closed.Error); }
        }
        finally
        {
            updates.Changed -= Changed;
            updates.DialogOpen = false;
            if (!_closing && ReferenceEquals(owner, this)) { FocusSelected(); }
        }
    }
}
