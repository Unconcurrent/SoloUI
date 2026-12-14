using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Extensions;
using SoloUI.Terminal.Platform;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (e.Handled || !DispatchShortcut(SettingsPane(), e, ShortcutFocus.Window)) { return base.OnKeyDown(e); }
        e.Handled = true;
        return default;
    }

    private TerminalView? SettingsPane() => FocusedPane(FocusedControl) ?? _searchTarget ??
        (_tabs.SelectedPage is { } page && _titles.TryGetValue(page, out var title) ? title.Active : LastTerminal);

    private async ValueTask ShowSettings()
    {
        using var dialog = new Dialog { Title = "Settings", Size = new SizeF(610, 535) };
        var preferences = new TabPage { Text = "Preferences" };
        var integration = new TabPage { Text = "Desktop integration" };
        var sections = new TabView { Dock = Edges.Fill };
        sections.Pages.Add(preferences);
        sections.Pages.Add(integration);
        var sessions = new TabPage { Text = "Sessions" };
        sections.Pages.Add(sessions);
        var close = new Button { Text = "Cancel", Style = ButtonStyle.Secondary };
        close.Click += (_, _) =>
        {
            dialog.DialogResult = DialogResult.Cancel;
            return default;
        };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Dock = Edges.Bottom,
            HorizontalAlignment = Alignment.End,
            Margin = new(0, 10, 0, 0),
        };
        actions.Controls.Add(close);
        var updates = new Button { Name = "CheckForUpdates", Text = "Check for updates", Style = ButtonStyle.Secondary };
        updates.Click += (_, _) => ShowUpdates(dialog);
        actions.Controls.Add(updates);
        using var shellListing = new CancellationTokenSource();
        var listingToken = shellListing.Token;
        StackPanel body;
        TerminalSettingsEditor? backdropEditor = null;
        TerminalShortcutEditor? shortcutEditor = null;
        var shortcuts = new TabPage { Text = "Shortcuts" };
        sections.Pages.Add(shortcuts);
        try
        {
            var pane = SettingsPane();
            var configPath = pane?.UserConfigPath ?? _userConfigPath ?? TerminalProfileLoader.AutomaticPath();
            var file = TerminalSettingsFile.Load(configPath);
            var shortcutsDraft = CreateShortcutEditor(pane, file);
            shortcutEditor = shortcutsDraft;
            shortcuts.Content = shortcutsDraft;
            var editor = new TerminalSettingsEditor(Application.Fonts, file, () =>
                pane?.LaunchDirectory ?? InheritedDirectory(pane) ?? pane?.CallerDirectory ?? Environment.CurrentDirectory,
                backdropOwner: this);
            backdropEditor = editor;
            if (OperatingSystem.IsWindows())
            {
                Application.Dispatcher.Post(() => editor.LoadShellChoicesAsync(listingToken));
            }
            body = editor;
            var save = new Button { Text = "Save", Name = "SaveSettings", Style = ButtonStyle.Primary };
            save.Click += (_, _) =>
            {
                SaveSettings(dialog, sections, preferences, shortcuts, editor, shortcutsDraft, configPath);
                return default;
            };
            actions.Controls.Add(save);
            dialog.DefaultButton = save;
        }
        catch (Exception error) when (TerminalSettingsEditor.IsFileError(error))
        {
            body = new StackPanel();
            body.Controls.Add(new Label { Text = error.Message, Wrapping = TextWrapping.Wrap });
        }
        var desktop = new StackPanel { Spacing = 10, Padding = new(12) };
        if (TerminalRegistration.ForDesktop() is { } registration)
        {
            var panel = new TerminalRegistrationPanel(registration, dialog);
            desktop.Controls.Add(panel);
            Application.Dispatcher.Post(panel.ReadAsync);
        }
        else if (OperatingSystem.IsMacOS())
        {
            desktop.Controls.Add(new Label
            {
                Text = "macOS does not offer a system-wide default terminal chooser. Open SoloTerm from Applications or with soloterm.",
                Wrapping = TextWrapping.Wrap,
            });
        }
        else if (OperatingSystem.IsLinux())
        {
            desktop.Controls.Add(new Label
            {
                Text = "This desktop has no supported default terminal chooser.",
                Wrapping = TextWrapping.Wrap,
            });
        }
        preferences.Content = new ScrollView { Dock = Edges.Fill, Content = body };
        integration.Content = new ScrollView { Dock = Edges.Fill, Content = desktop };
        sessions.Content = new ScrollView { Dock = Edges.Fill, Content = CreateSessionSettings(dialog) };
        await using var extensions = new ExtensionSettings(Application, sections, InheritedDirectory(SettingsPane()),
            ScriptWindowId, OpenActivatedTabs);
        sections.Pages.Insert(4, extensions.Page);
        dialog.Controls.Add(actions);
        dialog.Controls.Add(sections);
        dialog.CancelButton = close;

        if (backdropEditor is not null) { BackdropChanged += RefreshBackdrop; }
        try
        {
            var showing = dialog.ShowDialogAsync(this);
            RefreshExtensionActivity();
            var shown = await showing;
            if (!shown.IsSuccess) { await System.Console.Error.WriteLineAsync($"Could not show Settings: {shown.Error.Message}"); }
        }
        finally
        {
            shortcutEditor?.Dispose();
            if (backdropEditor is not null) { BackdropChanged -= RefreshBackdrop; }
            await shellListing.CancelAsync();
            RefreshExtensionActivity();
            if (_tabs.SelectedPage?.Content is { } root && !InView(FocusedControl, root)) FocusSelected();
        }

        ValueTask RefreshBackdrop(object sender, EventArgs args)
        {
            backdropEditor?.RefreshBackdropSettings();
            return default;
        }
    }
    private TerminalShortcutEditor CreateShortcutEditor(TerminalView? pane, TerminalSettingsFile file)
    {
        string? path = EditableProfilePath(pane);
        var shortcutFile = path is null ? null : TerminalExtensions.PackagePaths.Equals(file.Path, path)
            ? file : TerminalSettingsFile.Load(path);
        return new(shortcutFile, pane?.CurrentActions ?? _windowActions, TerminalExtensions.For(Application));
    }

    private void SaveSettings(Dialog dialog, TabView sections, TabPage preferences, TabPage shortcuts,
        TerminalSettingsEditor editor, TerminalShortcutEditor shortcutEditor, string configPath)
    {
        if (!shortcutEditor.ValidateDraft())
        {
            sections.Select(shortcuts);
            return;
        }
        bool commonFile = TerminalExtensions.PackagePaths.Equals(configPath, shortcutEditor.ProfilePath);
        if (!editor.TrySave(commonFile && shortcutEditor.HasEdits ? shortcutEditor.Edits() : null, out var preferenceFailure))
        {
            if (preferenceFailure == TerminalSettingsEditor.SaveFailure.ProfileWrite &&
                commonFile && shortcutEditor.HasEdits && sections.SelectedPage == shortcuts)
            {
                shortcutEditor.ShowError(editor.SaveError);
            }
            else
            {
                sections.Select(preferences);
                if (preferenceFailure == TerminalSettingsEditor.SaveFailure.FontSize && preferences.Content is ScrollView viewport)
                    editor.RevealFontSizeError(viewport);
            }
            return;
        }
        if (!commonFile && !shortcutEditor.TrySave())
        {
            sections.Select(shortcuts);
            return;
        }
        if (shortcutEditor.HasEdits && shortcutEditor.ProfilePath is { } path)
        {
            try { PublishProfileEdits(path, TerminalSettingsFile.Load(path).ReadProfile()); }
            catch (Exception failure) when (TerminalSettingsEditor.IsFileError(failure))
            {
                sections.Select(shortcuts);
                shortcutEditor.ShowError(failure.Message);
                return;
            }
        }
        Backdrop = editor.BackdropRequest;
        dialog.DialogResult = DialogResult.OK;
    }

}
