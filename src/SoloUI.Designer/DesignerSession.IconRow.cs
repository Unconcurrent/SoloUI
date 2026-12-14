using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _buttonIconMember =
        Button.DesignInfo.Members.Single(static member => member.Name == nameof(Button.Icon));
    private static readonly DesignMember _checkedIconMember =
        CheckBox.DesignInfo.Members.Single(static member => member.Name == nameof(CheckBox.CheckedIcon));
    private static readonly DesignMember _uncheckedIconMember =
        CheckBox.DesignInfo.Members.Single(static member => member.Name == nameof(CheckBox.UncheckedIcon));
    private readonly List<IconRow> _iconRows = [];

    private bool TryAddIconValueRow(object owner, DesignMember member, StackPanel section)
    {
        if (!_catalog.UsesStockIconEditor) { return false; }
        if (owner is Button button && ReferenceEquals(member, _buttonIconMember))
        {
            _iconRows.Add(new(this, button, member, section, () => button.Attachment,
                () => button.EffectiveTheme.StateTextColor(button.ForeColor, button.VisualState)));
            return true;
        }
        if (owner is CheckBox box && (ReferenceEquals(member, _checkedIconMember) || ReferenceEquals(member, _uncheckedIconMember)))
        {
            bool isChecked = ReferenceEquals(member, _checkedIconMember);
            _iconRows.Add(new(this, box, member, section, () => box.Attachment,
                () => CheckBox.ResolveArtworkTint(box.EffectiveTheme,
                    isChecked ? box.CheckedIconColor : box.UncheckedIconColor, box.VisualState), stateArtwork: true));
            return true;
        }
        if (owner is MenuItem item && ReferenceEquals(member, _menuItemIconMember))
        {
            _iconRows.Add(new(this, item, member, section, () => item.Attachment,
                () => item.ArtworkTint(item.Window?.EffectiveTheme ?? _original.EffectiveTheme)));
            return true;
        }
        return false;
    }

    private sealed class IconRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly object _target;
        private readonly DesignMember _member;
        private readonly Func<int> _readAttachment;
        private readonly Func<Color> _readTint;
        private readonly bool _stateArtwork;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { HorizontalAlignment = Alignment.Start };
        private readonly Label _declaration = new();
        private readonly PaintBox _preview;
        private Basis _live;
        private int _revision;
        private Color _tint;

        internal IconRow(DesignerSession session, object target, DesignMember member, StackPanel section,
            Func<int> readAttachment, Func<Color> readTint, bool stateArtwork = false)
        {
            _session = session;
            _target = target;
            _member = member;
            _section = section;
            _readAttachment = readAttachment;
            _readTint = readTint;
            _stateArtwork = stateArtwork;
            string prefix = member is IDesignContent ? "Reference" : "Property";
            _choice.Name = prefix + member.Name;
            _declaration.Name = stateArtwork ? "IconDeclaration" + member.Name : "IconDeclaration";
            _choice.OpenChoices = Open;
            _preview = CreateIconPreview("Preview" + prefix + member.Name, () => _live.Icon, _ => _readTint(), stateArtwork);
            Controls.Add(new Label { Text = member.Name });
            Controls.Add(_declaration);
            Controls.Add(_preview);
            Controls.Add(_choice);
            section.Controls.Add(this);
            _live = Read();
            _tint = _readTint();
            Present();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        private Basis Read()
        {
            if (_member is IDesignValue value)
            {
                return new(value.Read(_target) as Icon, value.TryReadDeclared(_target, out _), _readAttachment(), null);
            }
            var reference = _session.ReadIconReference(_target, _member, (IDesignContent)_member);
            return new(reference.Live, reference.Recorded is not null, _readAttachment(), reference.Recorded);
        }

        internal bool NeedsRefresh => IsCurrent && (Read() != _live || _readTint() != _tint);

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (current != _live)
            {
                _live = current;
                _revision++;
                Present();
            }
            var tint = _readTint();
            if (tint != _tint)
            {
                _tint = tint;
                _preview.Invalidate(Affects.Paint);
            }
        }

        private void Present()
        {
            _declaration.Text = _live.Declared ? "Explicit" : "Default";
            var icon = _live.Icon;
            _choice.Text = icon is null ? (_stateArtwork ? "None (standard indicator)" : "None")
                : _session._catalog.TryExternalResource(icon, out var expression) ? ResourceCaption(expression!)
                : CanWriteInline(icon) ? "Current" : "Current artwork (preview only)";
            _preview.Invalidate(Affects.Paint);
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!CanEdit() || _choice.Choices.IsOpen) { return default; }
            Refresh();
            Present();
            int revision = _revision;
            var choices = _choice.Choices.Controls;
            while (choices.Count > 0)
            {
                var old = choices[^1];
                choices.RemoveAt(choices.Count - 1);
                old.Dispose();
            }

            if (_member is IDesignValue) { Add("Default artwork", null, useDefault: true); }
            Add(_stateArtwork ? "None (standard indicator)" : "None", null);
            var resources = _session.ReferenceChoices(_target, typeof(Icon));
            foreach (var (instance, name) in resources) { Add(name, (Icon)instance); }
            AddInline(_live.Icon);

            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            return default;

            void AddInline(Icon? icon)
            {
                if (icon is not null && CanWriteInline(icon) &&
                    !resources.Any(resource => ReferenceEquals(resource.Instance, icon)))
                {
                    Add("Current", icon);
                }
            }

            void Add(string name, Icon? icon, bool useDefault = false)
            {
                bool selected = _live.Declared ? !useDefault && ReferenceEquals(_live.Icon, icon) : useDefault;
                var command = new MenuItem(name) { Checked = selected };
                command.Click += (_, _) =>
                {
                    if (!CanEdit()) { return default; }
                    Refresh();
                    if (revision != _revision)
                    {
                        ShowError("Live artwork changed. Reopen the choices and select the artwork again.");
                        return default;
                    }
                    return Commit(icon, reset: useDefault);
                };
                choices.Add(command);
            }
        }

        private ValueTask Commit(Icon? icon, bool reset)
        {
            if (!reset && icon is not null && !CanWriteInline(icon) &&
                !_session._catalog.TryExternalResource(icon, out _))
            {
                ShowError("The current artwork has no authoring source. Choose registered artwork or None.");
                return default;
            }
            bool edited = _member is IDesignValue value
                ? _session.EditValue(_target, _member, value, this, _section, ShowError, () =>
                {
                    if (reset) { value.Reset(_target); }
                    else { value.SetValue(_target, icon); }
                })
                : _session.EditIconReference(_target, _member, (IDesignContent)_member, icon, this, _section, ShowError);
            if (edited)
            {
                Refresh();
                Present();
            }
            return default;
        }

        private void ShowError(string message) => _session._status.Text = message;

        private bool CanWriteInline(Icon icon) => _member is IDesignValue && CodeWriters.HasIconSource(icon);

        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError, _member);

        private readonly record struct Basis(Icon? Icon, bool Declared, int Attachment, DesignContentRelation? Reference);
    }
}
