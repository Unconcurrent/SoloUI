using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class ContextMenuRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _owner;
        private readonly IDesignContent _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "ReferenceContextMenu", HorizontalAlignment = Alignment.Start };
        private readonly Label _current = new() { Name = "ContextMenuDeclaration", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "ContextMenuError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly Button _inspect = new() { Name = "InspectContextMenu", Text = "Inspect menu contents", Style = ButtonStyle.Ghost };
        private ContextMenuState _observed;
        private int _revision;

        internal ContextMenuRow(DesignerSession session, Control owner, IDesignContent entry, StackPanel section)
        {
            _session = session;
            _owner = owner;
            _entry = entry;
            _section = section;
            _attachment = owner.Attachment;
            _choice.OpenChoices = Open;
            _inspect.Click += (_, _) =>
            {
                if (IsCurrent) { _session.InspectMenuContext(_owner, _observed.Live); }
                return default;
            };
            Controls.Add(new Label { Text = "ContextMenu" });
            Controls.Add(_current);
            Controls.Add(_choice);
            Controls.Add(_inspect);
            Controls.Add(_error);
            section.Controls.Add(this);
            _observed = session.ReadContextMenu(owner);
            Present();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_owner, this, _section);

        internal void RefreshOwner(Control owner)
        {
            if (ReferenceEquals(owner, _owner) && IsCurrent) { Refresh(); }
        }

        private void Refresh()
        {
            var current = _session.ReadContextMenu(_owner);
            if (SameContextMenuState(current, _observed)) { return; }
            _observed = current;
            _revision++;
            Present();
        }

        private void Present()
        {
            _current.Text = _observed.Live is null && _observed.Recorded is null
                ? "Current: None (unset)" : "Current: " + NameOf(_observed.Live);
            _choice.Text = NameOf(_observed.Live);
            RefreshInspection();
        }

        internal void RefreshInspection() => _inspect.Visible = _session.CanInspectMenuContext(_owner, _observed.Live);

        private string NameOf(ContextMenu? menu)
        {
            if (menu is null) { return "None"; }
            if (_session._document.Find(menu) is { } item) { return item.Name; }
            return _session._catalog.TryExternalResource(menu, out var name) ? ResourceCaption(name!) : "Application menu (preview only)";
        }

        private bool CanEdit()
        {
            if (!IsCurrent) { return false; }
            if (_session.IsCurrentContextMenuOwner(_owner, _attachment)) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!CanEdit() || _choice.Choices.IsOpen) { return default; }
            Refresh();
            int revision = _revision;
            var choices = _choice.Choices.Controls;
            while (choices.Count > 0)
            {
                var old = choices[^1];
                choices.RemoveAt(choices.Count - 1);
                old.Dispose();
            }
            Add("None", null);
            foreach (var (instance, name) in _session.ReferenceChoices(_owner, typeof(ContextMenu)))
            {
                Add(name, (ContextMenu)instance);
            }
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            return default;

            void Add(string label, ContextMenu? menu)
            {
                var pick = new Draft(menu, menu?.Attachment ?? -1, revision);
                var command = new MenuItem(label)
                {
                    Checked = ReferenceEquals(_observed.Live, menu),
                    Enabled = _session.CanUseContextMenu(menu, requireSource: true),
                };
                command.Click += (_, _) => Choose(pick);
                choices.Add(command);
            }
        }

        private ValueTask Choose(Draft pick)
        {
            if (!CanEdit()) { return default; }
            Refresh();
            if (!CanChoose(pick)) { return default; }
            if (_session.EditContextMenu(_owner, _entry, pick.Menu, _attachment, ShowError))
            {
                ShowError(string.Empty);
                Refresh();
            }
            return default;
        }

        private bool CanChoose(Draft pick)
        {
            var requested = pick.Menu;
            if (!_session.CanUseContextMenu(requested, requireSource: true))
            {
                ShowError(requested is not null && !_session.HasContextMenuSource(requested)
                    ? "The application menu can be inspected. Choose an authored or registered menu, or None."
                    : _unavailableContextMenu);
                return false;
            }
            if (requested is not null && requested.Attachment != pick.Attachment)
            {
                ShowError("The selected menu's attachment changed. Select it again.");
                return false;
            }
            if (pick.Revision != _revision)
            {
                ShowError("The live context menu changed. Open the choices and select again.");
                return false;
            }
            return true;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct Draft(ContextMenu? Menu, int Attachment, int Revision);
    }
}
