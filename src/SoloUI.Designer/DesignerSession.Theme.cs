using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _themeMember =
        Window.DesignInfo.Members.Single(static member => member.Name == nameof(Window.Theme));
    private ThemeRow? _themeRow;

    private bool TryAddThemeRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(owner, _original) || !ReferenceEquals(member, _themeMember) || !_catalog.UsesStockThemeEditor)
        {
            return false;
        }
        _themeRow = new(this, entry, section);
        return true;
    }

    private sealed class ThemeRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Window _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly List<(string Name, Theme? Value)> _options =
        [
            ("Inherit application theme", null),
            ("System Default", Theme.Default),
            ("White", Theme.White),
            ("Black", Theme.Black),
        ];
        private readonly ComboBox _choice = new() { Name = "PropertyTheme" };
        private readonly Label _declaration = new() { Name = "ThemeDeclaration" };
        private readonly Label _effective = new() { Name = "EffectiveTheme" };
        private Theme? _observed;
        private Theme? _shownEffective;
        private int _acceptedIndex = -1;
        private bool _stale;

        internal ThemeRow(DesignerSession session, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = session._original;
            _entry = entry;
            _section = section;
            foreach (var resource in session._catalog.ExternalResources)
            {
                if (resource.Key is Theme theme && FindOption(theme) < 0) { _options.Add((ResourceCaption(resource.Value), theme)); }
            }
            _choice.Items = _options.Select(static option => option.Name).ToArray();
            session.BindInspectorCompletion(_choice, Commit, () => IsCurrent, AcceptCurrent);
            Controls.Add(new Label { Text = "Theme" });
            Controls.Add(_declaration);
            Controls.Add(_effective);
            Controls.Add(_choice);
            section.Controls.Add(this);
            AcceptCurrent();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);

        internal bool NeedsRefresh => IsCurrent && (!ReferenceEquals(_target.Theme, _observed) ||
            !ReferenceEquals(_target.EffectiveTheme, _shownEffective));

        private int FindOption(Theme? theme)
        {
            for (int i = 0; i < _options.Count; i++)
            {
                if (ReferenceEquals(_options[i].Value, theme)) { return i; }
            }
            return -1;
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var theme = _target.Theme;
            if (!ReferenceEquals(theme, _observed))
            {
                bool dirty = _choice.SelectedIndex != _acceptedIndex;
                _observed = theme;
                ShowDeclaration();
                if (dirty) { _stale = true; }
                else { AcceptDraft(); }
            }
            ShowEffective();
        }

        private void ShowDeclaration()
        {
            int index = FindOption(_observed);
            _declaration.Text = _observed is null ? "Inherited from application"
                : index < 0 ? "Unregistered current theme" : _options[index].Name;
        }

        private void ShowEffective()
        {
            var theme = _target.EffectiveTheme;
            if (ReferenceEquals(theme, _shownEffective)) { return; }
            _shownEffective = theme;
            _effective.Text = FormattableString.Invariant(
                $"Background #{unchecked((uint)theme.Background.ToArgb()):X8}   Primary #{unchecked((uint)theme.Primary.ToArgb()):X8}");
        }

        private void AcceptCurrent()
        {
            _observed = _target.Theme;
            ShowDeclaration();
            ShowEffective();
            AcceptDraft();
        }

        private void AcceptDraft()
        {
            _acceptedIndex = FindOption(_observed);
            _choice.SelectedIndex = _acceptedIndex;
            _choice.ErrorText = string.Empty;
            _stale = false;
        }

        private ValueTask Commit()
        {
            if (!_session.CanEdit(_target, this, _section, ShowError, _themeMember)) { return default; }
            Refresh();
            if (_stale)
            {
                _stale = false;
                ShowError("The live theme changed. Choose the value again.");
                return default;
            }
            int selected = _choice.SelectedIndex;
            if (selected < 0) { ShowError("Choose a theme or inherit the application theme."); }
            else if (_options[selected].Value is { } value) { Edit(() => _entry.SetValue(_target, value)); }
            else { Edit(() => _entry.Reset(_target)); }
            return default;
        }

        private void ShowError(string message) => _choice.ErrorText = message;

        private void Edit(Action change)
        {
            if (_session.EditValue(_target, _themeMember, _entry, this, _section, ShowError, change)) { AcceptCurrent(); }
        }
    }
}
