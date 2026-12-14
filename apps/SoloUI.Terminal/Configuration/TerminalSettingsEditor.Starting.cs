using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal.Configuration;

internal sealed partial class TerminalSettingsEditor
{
    private readonly ComboBox _shell = new() { Name = "SettingsDefaultShell", HorizontalAlignment = Alignment.Stretch };
    private readonly Label _shellAvailability = new() { Visible = false, Wrapping = TextWrapping.Wrap };
    private readonly ComboBox _directoryMode = new()
    {
        Name = "SettingsStartingDirectory",
        Items = ["Inherited", "Manual"],
    };
    private readonly TextBox _directoryPath = new() { Name = "SettingsManualDirectory", HorizontalAlignment = Alignment.Stretch };
    private readonly Func<string> _inheritedDirectory;
    private List<ShellOption> _shellOptions = [];

    private string CurrentShell => _profile.DefaultShell ??
        (_profile.Shell is null ? TerminalShells.Default : TerminalShells.Profile);

    private void AddStartingSettings()
    {
        Controls.Add(new Label { Text = "Default shell" });
        Controls.Add(_shell);
        Controls.Add(_shellAvailability);
        Controls.Add(new Label { Text = "Starting working directory" });
        Controls.Add(_directoryMode);
        Controls.Add(_directoryPath);

        SetShellOptions(TerminalShells.BuiltIns(), CurrentShell);
        _shell.SelectionChanged += (_, _) => { RefreshShellAvailability(); return default; };
        _directoryMode.SelectedIndex = (int)_profile.StartingDirectoryMode;
        _directoryPath.Text = _profile.ManualDirectory ?? string.Empty;
        _directoryMode.SelectionChanged += (_, _) => { RefreshDirectory(); return default; };
        RefreshDirectory();
    }

    private ShellOption? SelectedShell => (uint)_shell.SelectedIndex < _shellOptions.Count
        ? _shellOptions[_shell.SelectedIndex] : null;

    private void RefreshShellAvailability()
    {
        bool missing = SelectedShell is { Available: false };
        _shellAvailability.Visible = missing;
        if (missing)
        {
            _shellAvailability.Text = $"This shell is unavailable here. New shells use {_shellOptions[0].Title}.";
        }
    }

    internal async ValueTask LoadShellChoicesAsync(CancellationToken cancellation)
    {
        try
        {
            var choices = await TerminalShells.ListAsync(cancellation);
            if (!cancellation.IsCancellationRequested && !IsDisposed)
            {
                SetShellOptions(choices, SelectedShell?.Id ?? CurrentShell);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private void SetShellOptions(List<ShellChoice> choices, string selected)
    {
        var options = new List<ShellOption>(choices.Count + 3)
        {
            new(TerminalShells.Default, $"Default ({choices[0].Title})"),
        };
        if (_profile.Shell is { } profileShell)
        {
            options.Add(new(TerminalShells.Profile, $"Profile shell ({profileShell})"));
        }
        foreach (var shell in choices) { options.Add(new(shell.Id, shell.Title)); }
        int index = options.FindIndex(item => item.Id.Equals(selected, StringComparison.Ordinal));
        if (index < 0)
        {
            index = options.Count;
            options.Add(new(selected, $"{selected} (unavailable)", Available: false));
        }
        _shellOptions = options;
        _shell.Items = options.Select(item => item.Title).ToArray();
        _shell.SelectedIndex = index;
        RefreshShellAvailability();
    }

    private void RefreshDirectory()
    {
        _directoryPath.Visible = _directoryMode.SelectedIndex == (int)StartingDirectoryMode.Manual;
        if (_directoryPath.Visible) { FillBlankDirectory(); }
    }

    private void FillBlankDirectory()
    {
        if (string.IsNullOrWhiteSpace(_directoryPath.Text)) { _directoryPath.Text = _inheritedDirectory(); }
    }

    private bool AddStartingEdits(List<TerminalSettingsFile.Edit> changes)
    {
        if (SelectedShell is not { } shell) { return ShowError("Choose a default shell."); }
        if (shell.Id != CurrentShell)
        {
            changes.Add(TerminalSettingsFile.Edit.Quoted("default_shell", shell.Id, "Choose a valid default shell."));
        }

        var mode = (StartingDirectoryMode)_directoryMode.SelectedIndex;
        if (mode is not (StartingDirectoryMode.Manual or StartingDirectoryMode.Inherited))
        {
            return ShowError("Choose a starting working directory mode.");
        }
        if (mode != _profile.StartingDirectoryMode)
        {
            changes.Add(new("starting_directory_mode", mode == StartingDirectoryMode.Manual ? "manual" : "inherited"));
        }
        if (mode != StartingDirectoryMode.Manual) { return true; }

        FillBlankDirectory();
        string directory = _directoryPath.Text;
        if (mode == _profile.StartingDirectoryMode && string.Equals(directory, _profile.ManualDirectory, StringComparison.Ordinal))
        {
            return true;
        }
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
        {
            _directoryPath.ErrorText = "Choose an existing absolute directory.";
            _directoryPath.Focus();
            return ShowError("The starting working directory must be an existing absolute path.");
        }
        _directoryPath.ErrorText = string.Empty;
        if (!string.Equals(directory, _profile.ManualDirectory, StringComparison.Ordinal))
        {
            changes.Add(TerminalSettingsFile.Edit.Quoted("starting_directory", directory, "Choose a valid starting working directory."));
        }
        return true;
    }

    private sealed record ShellOption(string Id, string Title, bool Available = true);
}
