using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _cursorMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.Cursor));
    private CursorRow? _cursorRow;

    private void OnInspectorCursorChanged(Control control) => _cursorRow?.RefreshTarget(control);

    private bool TryAddCursorRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockCursorEditor || !ReferenceEquals(member, _cursorMember) || owner is not Control control)
        {
            return false;
        }
        _cursorRow = new(this, control, entry, section);
        return true;
    }

    private sealed class CursorRow : StackPanel
    {
        private const string _defaultChoice = "None (use default)";
        private const string _currentChoice = "Current (preview only)";
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyCursor", HorizontalAlignment = Alignment.Start };
        private readonly Label _declaration = new() { Name = "CursorDeclaration", Wrapping = TextWrapping.Wrap };
        private readonly Label _sample = new() { Name = "CursorSample", Text = "Hover to preview", Padding = new(8, 4), Visible = false };
        private readonly Label _fallback = new() { Text = "The region or parent chooses the cursor.", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "CursorDraftError", Wrapping = TextWrapping.Wrap, Visible = false };
        private Basis _live;
        private int _revision;

        internal CursorRow(DesignerSession session, Control target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            _choice.OpenChoices = Open;
            Controls.Add(new Label { Text = "Cursor" });
            Controls.Add(_declaration);
            Controls.Add(_choice);
            Controls.Add(_sample);
            Controls.Add(_fallback);
            Controls.Add(_error);
            section.Controls.Add(this);
            _live = Read();
            Present();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError);
        private Basis Read() => new(_target.Cursor, _target.Attachment);
        internal bool NeedsRefresh => IsCurrent && Read() != _live;

        internal void RefreshTarget(Control target)
        {
            if (ReferenceEquals(_target, target)) { Refresh(); }
        }

        internal void Refresh()
        {
            if (!NeedsRefresh) { return; }
            _live = Read();
            _revision++;
            Present();
        }

        private string Display(Cursor? cursor) => cursor switch
        {
            null => _defaultChoice,
            { Kind: not SystemCursor.Custom } => cursor.Name,
            _ => _session._catalog.TryExternalResource(cursor, out var expression) ? ResourceCaption(expression!) : _currentChoice,
        };

        private void Present()
        {
            _declaration.Text = _live.Cursor is null ? "No local cursor" : "Local: " + Display(_live.Cursor);
            var preview = _live.Cursor;
            _choice.Text = Display(preview);
            _sample.Cursor = preview;
            _sample.Visible = preview is not null;
            _fallback.Visible = preview is null;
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
                var previous = choices[^1];
                choices.RemoveAt(choices.Count - 1);
                previous.Dispose();
            }

            Add(_defaultChoice, null);
            foreach (var (name, cursor) in PrimitiveEditors.NamedCursors) { Add(name, cursor); }
            foreach (var asset in _session._catalog.ExternalResources)
            {
                if (asset.Key is Cursor { Kind: SystemCursor.Custom } cursor) { Add(ResourceCaption(asset.Value), cursor); }
            }
            if (_live.Cursor is { } current && !CanWrite(current)) { Add(_currentChoice, current); }

            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            return default;

            void Add(string name, Cursor? cursor)
            {
                var command = new MenuItem(name)
                {
                    Checked = ReferenceEquals(_live.Cursor, cursor),
                    Enabled = cursor is null || CanWrite(cursor),
                };
                command.Click += (_, _) => Choose(cursor, revision);
                choices.Add(command);
            }
        }

        private bool CanWrite(Cursor cursor) => cursor.Kind != SystemCursor.Custom ||
            _session._catalog.TryExternalResource(cursor, out _);

        private ValueTask Choose(Cursor? cursor, int revision)
        {
            if (!CanEdit()) { return default; }
            Refresh();
            if (revision != _revision)
            {
                ShowError("The live cursor changed. Open the choices and select again.");
                return default;
            }
            if (cursor is not null && !CanWrite(cursor))
            {
                ShowError("Choose a named or registered cursor to save this property.");
                return default;
            }
            if (_session.EditValue(_target, _cursorMember, _entry, this, _section, ShowError, () =>
            {
                if (cursor is null) { _entry.Reset(_target); }
                else { _entry.SetValue(_target, cursor); }
            }))
            {
                Refresh();
            }
            return default;
        }

        private void ShowError(string text)
        {
            _error.Text = text;
            _error.Visible = text.Length != 0;
        }

        private readonly record struct Basis(Cursor? Cursor, int Attachment);
    }
}
