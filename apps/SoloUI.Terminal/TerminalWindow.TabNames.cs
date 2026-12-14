using System.Drawing;
using SoloUI.Controls;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Extensions;
using SoloUI.Text;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private Menu? CreateTabNameMenu(TabPage page)
    {
        if (ReadTabNaming(page) is not { } target) return null;
        var caption = new MenuItem("Rename Tab\u2026");
        caption.Shortcut = target.Pane.CurrentActions.Hint(TerminalAction.RenameTab);
        caption.Click += (_, _) =>
        {
            Application.Dispatcher.Post(async () => { _ = await PromptTabNameAsync(page); });
            return default;
        };
        var menu = new Menu { Controls = [caption] };
        if (target.State.CustomName is not null)
        {
            var automatic = new MenuItem("Use Automatic Name");
            automatic.Shortcut = target.Pane.CurrentActions.Hint(TerminalAction.AutomaticTabName);
            automatic.Click += (_, _) => { Application.Dispatcher.Post(() => ResetTabName(page)); return default; };
            menu.Controls.Add(automatic);
        }
        if (page.Content is { } root) AddDockReturnItems(menu, ReadDockLocations(root));
        return menu;
    }

    private Menu? CreateDockReturnMenu(TabPage page)
    {
        if (page.Content is not { } root) return null;
        var groups = ReadDockLocations(root);
        if (groups.Length == 0) return null;
        var menu = new Menu();
        AddDockReturnItems(menu, groups);
        return menu;
    }

    private void AddDockReturnItems(Menu menu, (TerminalDockSplit Split, string? Location)[] groups)
    {
        if (groups.Length == 0) return;
        var targets = new Dictionary<MenuItem, TerminalDockSplit>(groups.Length);
        foreach (var (group, location) in groups)
        {
            string name = TerminalDockChrome.DockLabel(group, location)
                .Replace("&", "&&", StringComparison.Ordinal);
            var returnTab = new MenuItem($"Return {name} to Tab Bar");
            returnTab.Click += (_, _) => { QueueReturnDockedTab(group); return default; };
            menu.Controls.Add(returnTab);
            targets.Add(returnTab, group);
        }
        menu.HighlightChanged = item =>
        {
            if (item is not null && targets.TryGetValue(item, out var group) && DockOwner(group) == _tabs.SelectedPage &&
                group.Docked is { IsVisibleInTree: true } moving)
                ShowDockPreview(WindowBox(moving), split: true);
            else
                ClearDockPreview();
        };
    }

    private TabNameTarget? ReadTabNaming(TabPage page)
    {
        if (!OwnsTab(page) || !_titles.TryGetValue(page, out var title)) return null;
        var pane = title.Active;
        if (pane.IsDisposingOrDisposed || OwningTitlePage(pane) != page) return null;
        var directory = NamingDirectory(pane, out bool reported);
        var path = EditableProfilePath(pane);
        string? custom = directory is { } key ? pane.CurrentTabNames.Find(key) : null;
        return new(pane, directory, path,
            new(directory?.DisplayPath, reported, AutomaticTabTitle(title), custom, path is not null && directory is not null));
    }

    private static TabNameDirectory? NamingDirectory(TerminalView pane, out bool reported)
    {
        reported = true;
        if (pane.RemoteNamingDirectory is { } remote) return remote;
        if (pane.LocalNamingDirectory is { } local) return local;
        reported = false;
        return pane.LaunchTabDirectory;
    }

    private static string? RememberedTabName(TerminalView pane) =>
        NamingDirectory(pane, out _) is { } key ? pane.CurrentTabNames.Find(key) : null;

    internal ScriptTabNaming? ReadScriptTabNaming(TabPage page) => ReadTabNaming(page)?.State;

    internal string? SetTabName(TabPage page, string? name, string? expectedDirectory = null)
    {
        if (ReadTabNaming(page) is not { Directory: { } directory, Profile: { } profile })
            return "This tab has no writable directory profile.";
        if (expectedDirectory is not null && !MatchesNamingDirectory(directory, expectedDirectory))
            return "The active pane's directory changed.";
        try { SaveTabName(TerminalSettingsFile.Load(profile), directory, name); return null; }
        catch (Exception failure) when (TerminalSettingsEditor.IsFileError(failure) || failure is FormatException)
        {
            return failure.Message;
        }
    }

    private static bool MatchesNamingDirectory(TabNameDirectory directory, string expected) => directory.IsRemote
        ? string.Equals(directory.DisplayPath, expected, StringComparison.Ordinal)
        : TabNameDirectory.Local(expected) is { } local && TabNameDirectory.Comparer.Equals(local, directory);

    private void ResetTabName(TabPage page)
    {
        var original = SettingsPane();
        _tabs.DismissTabMenus();
        if (SetTabName(page, null) is { } error && original is { IsDisposed: false }) original.SetStatus(error);
        RestoreNamingFocus(original);
    }

    internal async ValueTask<bool> PromptTabNameAsync(TabPage page)
    {
        var original = SettingsPane();
        _tabs.DismissTabMenus();
        try
        {
            if (ReadTabNaming(page) is not { } target) return false;
            return await ShowRenameTabAsync(target);
        }
        finally { RestoreNamingFocus(original); }
    }

    private async ValueTask<bool> ShowRenameTabAsync(TabNameTarget target)
    {
        using var dialog = new Dialog { Title = "Rename Tab", Size = new SizeF(492, 302) };
        var body = new StackPanel { Spacing = 7, Dock = Edges.Fill, Padding = new(12) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Dock = Edges.Bottom,
            HorizontalAlignment = Alignment.End,
            Margin = new(0, 10, 0, 0),
        };
        var name = new TextBox
        {
            Name = "TabNameDraft",
            Text = target.State.CustomName ?? target.State.AutomaticName,
            HorizontalAlignment = Alignment.Stretch,
        };
        var message = new Label { Name = "TabNameStatus", Wrapping = TextWrapping.Wrap, Visible = false };
        var cancel = new Button { Text = "Cancel", Name = "CancelTabName", Style = ButtonStyle.Secondary };
        var rename = new Button { Text = "Rename", Name = "SaveTabName", Style = ButtonStyle.Primary };
        cancel.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        dialog.CancelButton = cancel;
        dialog.DefaultButton = rename;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(rename);

        body.Controls.Add(new Label
        {
            Text = target.Directory?.IsRemote == true ? "Remote directory"
                : target.State.ReportedDirectory ? "Working directory" : "Launch directory",
        });
        body.Controls.Add(new Label
        {
            Text = target.State.Directory ?? "Unavailable",
            Wrapping = TextWrapping.Wrap,
            Name = "TabNameDirectory",
        });
        if (!target.State.ReportedDirectory)
            body.Controls.Add(new Label { Text = "The shell has not reported a working directory.", Wrapping = TextWrapping.Wrap });
        body.Controls.Add(new Label
        {
            Text = "Automatic name: " + target.State.AutomaticName,
            Wrapping = TextWrapping.Wrap,
            Name = "AutomaticTabName",
        });
        body.Controls.Add(new Label { Text = "Name for this directory" });
        body.Controls.Add(name);
        body.Controls.Add(message);

        TerminalSettingsFile? file = null;
        if (target is { Profile: { } profile, Directory: not null })
        {
            try { file = TerminalSettingsFile.Load(profile); }
            catch (Exception failure) when (TerminalSettingsEditor.IsFileError(failure)) { ShowRenameError(failure.Message); }
        }
        else ShowRenameError("This tab has no writable directory profile.");
        name.Enabled = rename.Enabled = file is not null;

        rename.Click += (_, _) =>
        {
            if (file is null || target.Directory is not { } directory) return default;
            try
            {
                SaveTabName(file, directory, name.Text);
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception failure) when (TerminalSettingsEditor.IsFileError(failure) || failure is FormatException)
            {
                ShowRenameError(failure.Message);
                _ = name.Focus();
            }
            return default;
        };
        dialog.Controls.Add(buttons);
        dialog.Controls.Add(new ScrollView { Content = body, Dock = Edges.Fill });
        var showing = dialog.ShowDialogAsync(this);
        if (name.Enabled && name.Focus()) _ = name.GetCapability<IEditTarget>()?.SelectAll();
        var closed = await showing;
        if (!closed.IsSuccess)
        {
            await Application.ReportBuiltInFailureAsync(this, closed.Error);
            return false;
        }
        return closed.Value == DialogResult.OK;

        void ShowRenameError(string error)
        {
            message.Text = error;
            message.Visible = true;
        }
    }

    private void SaveTabName(TerminalSettingsFile file, TabNameDirectory directory, string? name)
    {
        file.Save([TerminalSettingsFile.Edit.TabName(directory, name)]);
        PublishProfileEdits(file.Path, TerminalSettingsFile.Load(file.Path).ReadProfile());
    }

    private void RestoreNamingFocus(TerminalView? original)
    {
        if (original is { IsDisposed: false } && original.Window == this && original.IsVisibleInTree)
            _ = FocusPane(original);
    }

    private sealed record TabNameTarget(TerminalView Pane, TabNameDirectory? Directory, string? Profile, ScriptTabNaming State);
}
