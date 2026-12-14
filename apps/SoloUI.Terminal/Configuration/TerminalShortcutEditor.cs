using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal.Configuration;

internal sealed class TerminalShortcutEditor : Panel
{
    private readonly TerminalSettingsFile? _file;
    private readonly TerminalActions _draft;
    private readonly TerminalExtensions _extensions;
    private readonly Dictionary<string, TerminalShortcutOverride> _edits = new(StringComparer.Ordinal);
    private readonly TextBox _search = new()
    {
        Name = "ShortcutSearch",
        Placeholder = "Search commands or keys",
        HorizontalAlignment = Alignment.Stretch,
    };
    private readonly StackPanel _commands = new() { Spacing = 3 };
    private readonly StackPanel _detail = new() { Spacing = 7, Padding = new(10, 0, 0, 0) };
    private readonly Label _message = new() { Name = "ShortcutSaveStatus", Wrapping = TextWrapping.Wrap, Visible = false };
    private string? _selected;
    private CaptureButton? _capture;
    private TerminalChord? _pending;
    private bool _restorePending;

    internal TerminalShortcutEditor(TerminalSettingsFile? file, TerminalActions fallback, TerminalExtensions extensions)
    {
        _file = file;
        _draft = (file?.ReadProfile().Actions ?? fallback).Draft();
        _extensions = extensions;
        Padding = new(12);
        var heading = new StackPanel { Dock = Edges.Top, Spacing = 8, Margin = new(0, 0, 0, 8) };
        string introduction = file is null
            ? "This window was opened without a profile. Its shortcuts are shown here for reference."
            : "Choose a command to edit its shortcuts. Apply them with Save.";
        heading.Controls.Add(new Label { Text = introduction, Wrapping = TextWrapping.Wrap });
        heading.Controls.Add(_search);
        heading.Controls.Add(_message);
        Controls.Add(heading);
        Controls.Add(new SplitView
        {
            Name = "ShortcutEditor",
            Orientation = Orientation.Horizontal,
            Dock = Edges.Fill,
            SplitterPosition = 240,
            First = new ScrollView { Content = _commands },
            Second = new ScrollView { Content = _detail },
        });
        _search.TextChanged += (_, _) => { RefreshCommands(); return default; };
        _extensions.Changed += Refresh;
        Refresh();
    }

    internal string? ProfilePath => _file?.Path;
    internal bool HasEdits => _edits.Count != 0;

    internal TerminalSettingsFile.Edit[] Edits() => _edits.Select(edit =>
        TerminalSettingsFile.Edit.Shortcut(edit.Key, edit.Value)).ToArray();

    internal bool ValidateDraft()
    {
        if (_pending is null && !_restorePending) return true;
        ShowError("Choose which command keeps the conflicting shortcut.");
        return false;
    }

    internal bool TrySave()
    {
        if (_file is null || !HasEdits) return true;
        try { _file.Save(Edits()); return true; }
        catch (Exception failure) when (TerminalSettingsEditor.IsFileError(failure))
        {
            ShowError(failure.Message);
            return false;
        }
    }

    internal void ShowError(string message)
    {
        _message.Text = message;
        _message.Visible = true;
    }

    private void Refresh()
    {
        RefreshCommands();
        RefreshDetail();
    }

    private void RefreshCommands()
    {
        string query = _search.Text.Trim();
        foreach (var control in _commands.Controls.ToArray()) control.Dispose();
        var matches = TerminalShortcutCatalog.Commands(_draft, _extensions).Where(command =>
            command.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            command.Group.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            _draft.Candidates(command.Id).Any(binding =>
                binding.Chord.Shortcut.ToString().Contains(query, StringComparison.CurrentCultureIgnoreCase)));
        foreach (var group in matches.GroupBy(command => command.Group))
        {
            _commands.Controls.Add(new ShortcutHeading { Text = group.Key, Margin = new(0, 6, 0, 2) });
            foreach (var command in group)
            {
                string id = command.Id;
                var button = new CommandButton
                {
                    Name = "Shortcut-" + id,
                    Text = command.Title,
                    ToolTipText = $"{command.Title}: {Summary(command)}",
                    Style = id == _selected ? ButtonStyle.Secondary : ButtonStyle.Ghost,
                    HorizontalAlignment = Alignment.Stretch,
                };
                button.Click += (_, _) =>
                {
                    _selected = id;
                    _pending = null;
                    _restorePending = false;
                    foreach (var child in _commands.Controls.OfType<Button>())
                        child.Style = child == button ? ButtonStyle.Secondary : ButtonStyle.Ghost;
                    RefreshDetail();
                    return default;
                };
                _commands.Controls.Add(button);
            }
        }
        if (_commands.Controls.Count == 0)
            _commands.Controls.Add(new Label { Text = "No matching commands." });
    }

    private string Summary(TerminalShortcutCommand command)
    {
        var chords = _draft.Effective(command.Id);
        string bindings = chords.Length == 0 ? "Unassigned" : string.Join(", ", chords.Select(chord => chord.Shortcut));
        return command.Available ? bindings : bindings + " · Extension unavailable";
    }

    private void RefreshDetail()
    {
        foreach (var control in _detail.Controls.ToArray()) control.Dispose();
        _capture = null;
        if (TerminalShortcutCatalog.Commands(_draft, _extensions).FirstOrDefault(command => command.Id == _selected) is not { } command)
        {
            _detail.Controls.Add(new Label { Text = "Select a command to see its bindings.", Wrapping = TextWrapping.Wrap });
            return;
        }
        _detail.Controls.Add(new ShortcutHeading { Text = command.Title, Wrapping = TextWrapping.Wrap });
        _detail.Controls.Add(new Label { Text = command.Scope + " · " + Summary(command), Wrapping = TextWrapping.Wrap });
        if (!command.Available)
            _detail.Controls.Add(new Label { Text = "Enable this extension to use its command.", Wrapping = TextWrapping.Wrap });

        if (_file is null)
        {
            foreach (var binding in VisibleBindings(command.Id)) AddBinding(command, binding);
            return;
        }

        if (_pending is { } chord) AddConflict(command, chord);
        if (_restorePending) AddRestoreConflict(command);
        _capture = new CaptureButton(Capture) { Text = "Add shortcut", Style = ButtonStyle.Secondary, Name = "CaptureShortcut" };
        _detail.Controls.Add(_capture);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        actions.Controls.Add(Action("Clear all", "ClearShortcuts", () => SetAndRefresh(command.Id, new(false, []))));
        if (TerminalShortcutCatalog.BuiltIn(command.Id) is not null)
            actions.Controls.Add(Action("Restore defaults", "RestoreShortcuts", () => Restore(command)));
        _detail.Controls.Add(actions);
        foreach (var binding in VisibleBindings(command.Id)) AddBinding(command, binding);
    }

    private IEnumerable<TerminalShortcutBinding> VisibleBindings(string id)
    {
        return _draft.Candidates(id).GroupBy(binding => binding.Chord)
            .Select(group => group.FirstOrDefault(_draft.IsEffective, group.Last()));
    }

    private void AddBinding(TerminalShortcutCommand command, TerminalShortcutBinding binding)
    {
        bool effective = _draft.IsEffective(binding);
        var label = new Label
        {
            Text = $"{binding.Chord.Shortcut} · {binding.Origin}" +
                (effective ? "" : $" · {ExplainOverride(binding.Chord, command.Id)}"),
            Wrapping = TextWrapping.Wrap,
            Margin = new(0, 3, 0, 0),
        };
        _detail.Controls.Add(label);
        if (effective && _file is not null)
            _detail.Controls.Add(Action($"Remove {binding.Chord.Shortcut}", "RemoveShortcut", () =>
                SetAndRefresh(command.Id, new(false, _draft.Effective(command.Id).Where(chord => chord != binding.Chord).ToArray()))));
    }

    private string ExplainOverride(TerminalChord chord, string command) => _draft.Resolve(chord) switch
    {
        { CommandId: { } id } when id != command => $"Used by {Title(id)}",
        { CommandId: null, Origin: var origin } => $"Cleared by {origin}",
        { CommandId: { } } => "Replaced by current binding",
        _ => "Cleared by Settings",
    };

    private string Title(string id) =>
        TerminalShortcutCatalog.Commands(_draft, _extensions).FirstOrDefault(command => command.Id == id)?.Title ?? id;

    private void Capture(TerminalChord chord)
    {
        if (_selected is not { } id) return;
        if (_draft.Resolve(chord) is { CommandId: { } owner } && owner != id)
        {
            _pending = chord;
            RefreshDetail();
            _detail.Controls.OfType<Button>().FirstOrDefault(button => button.Name == "KeepShortcut")?.Focus();
            return;
        }
        AddChord(id, chord);
    }

    private void AddConflict(TerminalShortcutCommand command, TerminalChord chord)
    {
        if (_draft.Resolve(chord)?.CommandId is not { } owner || owner == command.Id) return;
        _detail.Controls.Add(new Label
        {
            Name = "ShortcutConflict",
            Text = $"{chord.Shortcut} is used by {Title(owner)}.",
            Wrapping = TextWrapping.Wrap,
        });
        _detail.Controls.Add(Action("Keep existing binding", "KeepShortcut", () =>
        {
            _pending = null;
            RefreshDetail();
            _capture?.Focus();
        }));
        _detail.Controls.Add(Action($"Move shortcut to {command.Title}", "ReplaceShortcut", () =>
        {
            Set(owner, new(false, _draft.Effective(owner).Where(current => current != chord).ToArray()));
            AddChord(command.Id, chord);
        }));
    }

    private void Restore(TerminalShortcutCommand command)
    {
        _pending = null;
        var candidate = _draft.Draft();
        candidate.Configure(command.Id, new(true, []));
        if (candidate.Effective(command.Id).All(chord => _draft.Resolve(chord)?.CommandId is null ||
            _draft.Resolve(chord)?.CommandId == command.Id))
        {
            SetAndRefresh(command.Id, new(true, []));
            return;
        }
        _restorePending = true;
        RefreshDetail();
    }

    private void AddRestoreConflict(TerminalShortcutCommand command)
    {
        var defaults = new TerminalShortcutOverride(true, []);
        var candidate = _draft.Draft();
        candidate.Configure(command.Id, defaults);
        var conflicts = candidate.Effective(command.Id).Select(chord => (Chord: chord, Owner: _draft.Resolve(chord)?.CommandId))
            .Where(item => item.Owner is not null && item.Owner != command.Id).ToArray();
        if (conflicts.Length == 0) return;

        _detail.Controls.Add(new Label
        {
            Text = "Restoring defaults will take " + string.Join(", ", conflicts.Select(item =>
                $"{item.Chord.Shortcut} from {Title(item.Owner ?? "")}")) + ".",
            Wrapping = TextWrapping.Wrap,
        });
        _detail.Controls.Add(Action("Keep existing bindings", "KeepShortcutDefaults", () =>
        {
            _restorePending = false;
            RefreshDetail();
            _capture?.Focus();
        }));
        _detail.Controls.Add(Action("Restore and move shortcuts", "ReplaceShortcutDefaults", () =>
        {
            foreach (var group in conflicts.GroupBy(item => item.Owner ?? ""))
            {
                var removed = group.Select(item => item.Chord).ToHashSet();
                Set(group.Key, new(false, _draft.Effective(group.Key).Where(chord => !removed.Contains(chord)).ToArray()));
            }
            SetAndRefresh(command.Id, defaults);
        }));
    }

    private void AddChord(string id, TerminalChord chord) =>
        SetAndRefresh(id, new(false, [.. _draft.Effective(id).Append(chord).Distinct()]));

    private void SetAndRefresh(string id, TerminalShortcutOverride value)
    {
        _pending = null;
        _restorePending = false;
        _message.Visible = false;
        Set(id, value);
        Refresh();
        _capture?.Focus();
    }

    private void Set(string id, TerminalShortcutOverride value)
    {
        _edits.Remove(id);
        _edits.Add(id, value);
        _draft.Configure(id, value);
    }

    private static Button Action(string title, string name, Action click)
    {
        var button = new Button { Text = title, Name = name, Style = ButtonStyle.Secondary };
        button.Click += (_, _) => { click(); return default; };
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _extensions.Changed -= Refresh;
        base.Dispose(disposing);
    }

    private sealed class ShortcutHeading : Label
    {
        protected override Font DefaultFont(Theme theme) => new(theme.Font.Family, theme.Font.Size + 1, weight: 600);
    }

    private sealed class CommandButton : Button
    {
        internal CommandButton() => AlignCaption(Alignment.Start);
    }

    private sealed class CaptureButton(Action<TerminalChord> chosen) : Button
    {
        private bool _armed;

        protected override ValueTask OnClick(ActivationEventArgs e)
        {
            _armed = true;
            Text = "Press keys · Esc cancels";
            _ = Focus();
            return base.OnClick(e);
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (!_armed) return base.OnKeyDown(e);
            e.Handled = true;
            if (e.IsRepeat || !TerminalShortcutCatalog.IsChordKey(e.Key)) return default;
            Disarm();
            if (e.Key != Key.Escape || e.Modifiers != KeyModifiers.None) chosen(new(e.Key, e.Modifiers));
            return default;
        }

        internal override void FocusLeft()
        {
            if (_armed) Disarm();
            base.FocusLeft();
        }

        private void Disarm()
        {
            _armed = false;
            Text = "Add shortcut";
        }
    }
}
