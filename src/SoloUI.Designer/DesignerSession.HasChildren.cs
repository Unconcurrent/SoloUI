using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _hasChildrenMember =
        TreeNode.DesignInfo.Members.Single(static member => member.Name == nameof(TreeNode.HasChildren));

    private HasChildrenRow? _hasChildrenRow;

    private bool TryAddHasChildrenRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _hasChildrenMember) || owner is not TreeNode node) { return false; }
        var row = new HasChildrenRow(this, node, entry, section);
        _hasChildrenRow = row;
        section.Controls.Add(row);
        row.Refresh();
        return true;
    }

    private void OnInspectorTreeNodeStateChanged(TreeView tree)
    {
        if (_hasChildrenRow is { } row && ReferenceEquals(tree, row.Tree)) { row.Refresh(); }
    }

    private static void ChangeHasChildren(TreeNode node, IDesignValue entry, bool? value)
    {
        int revision = node.HasChildrenRevision + (node.HasChildrenHint == value ? 0 : 1);
        if (value.HasValue) { entry.SetValue(node, value.Value); }
        else { entry.Reset(node); }
        if (node.HasChildrenRevision != revision || node.HasChildrenHint != value)
        {
            throw new StaleHistoryException("The application changed the expansion hint during the edit.");
        }
    }

    private sealed class HasChildrenRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly TreeNode _node;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly HostedTextLifetime? _lifetime;
        private readonly Label _declaration = new() { Name = "HasChildrenDeclaration" };
        private readonly Label _saved = new() { Name = "SavedHasChildren", Visible = false };
        private readonly Label _state = new() { Name = "EffectiveHasChildren", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "HasChildrenError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly InspectorChoiceField? _choice;
        private readonly MenuItem? _advertise;
        private readonly MenuItem? _noHint;
        private readonly MenuItem? _defaultChoice;
        private readonly PropertyEditor? _custom;
        private readonly InspectorValueMode? _mode;
        private Basis _observed;
        private Presentation? _shown;
        private (Popup Popup, Basis Basis)? _opened;
        private int _request;

        internal HasChildrenRow(DesignerSession session, TreeNode node, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _node = node;
            _entry = entry;
            _section = section;
            _lifetime = ReadHostedTextLifetime(node, _hasChildrenMember);
            _observed = ReadBasis();

            Controls.Add(new Label { Text = nameof(TreeNode.HasChildren) });
            if (session._catalog.UsesStockBooleanEditor)
            {
                _choice = new() { Name = "PropertyHasChildren", HorizontalAlignment = Alignment.Start, OpenChoices = Open };
                _advertise = AddChoice(true);
                _noHint = AddChoice(false);
                _defaultChoice = AddDefaultChoice(_choice, "Use actual children", () => Choose(null));
                Controls.Add(_choice);
            }
            else
            {
                _custom = AddRegisteredEditor();
                _mode = new("HasChildren", "Use actual children") { Change = ChangeMode };
                Controls.Add(_mode);
            }
            Controls.Add(_declaration);
            Controls.Add(_saved);
            Controls.Add(_state);
            Controls.Add(_error);
        }

        internal Control? Tree => _lifetime?.Host;

        private PropertyEditor? AddRegisteredEditor()
        {
            PropertyEditor? editor;
            try
            {
                editor = _session.CreatePropertyEditor(_hasChildrenMember, _entry, _node.HasChildrenHint.GetValueOrDefault(),
                    multiline: false);
            }
            catch (ArgumentException failure)
            {
                Controls.Add(new Label { Text = failure.Message });
                return null;
            }
            if (editor is null) { return null; }

            editor.Control.Name = "PropertyHasChildren";
            Controls.Add(editor.Control);
            _session.TrackPropertyDraft(editor, () => Apply(editor));
            _session.BindInspectorCompletion(editor.Control, () => Apply(editor), () => !IsDisposed);
            return editor;
        }

        private ValueTask Apply(PropertyEditor editor)
        {
            int submitted = ++_request;
            void Error(string message) => editor.ErrorText = message;
            return _session.ApplyGuardedDraftAsync(editor, () => submitted == _request && Admit(Error),
                value => Commit((bool)value!, Error), () => editor.Accept(_entry, _node));
        }

        private bool Admit(Action<string> showError)
        {
            if (!CanEdit(showError)) { return false; }
            var basis = ReadBasis();
            if (basis == _observed) { return true; }
            _observed = basis;
            showError("The expansion hint changed. Review the value and press Enter again.");
            return false;
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return _custom is { } editor ? Apply(editor) : default; }
            _request++;
            if (Commit(null, ShowError)) { _custom?.Accept(_entry, _node); }
            return default;
        }

        private MenuItem AddChoice(bool value)
        {
            var item = new MenuItem(Caption(value));
            item.Click += (_, _) => Choose(value);
            _choice!.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice is not { } choice || choice.Choices.IsOpen || !CanEdit(ShowError)) { return default; }
            Refresh();
            var basis = ReadBasis();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(choice.Choices, choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = (popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(bool? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } pending ||
                !ReferenceEquals(_choice?.Choices.ShowingPopup, pending.Popup) || !CanEdit(ShowError))
            {
                return default;
            }
            if (pending.Basis != ReadBasis())
            {
                ShowError("The expansion hint changed. Open the choices again.");
                return default;
            }
            _ = Commit(value, ShowError);
            return default;
        }

        private bool CanEdit(Action<string> showError) =>
            _session.CanEdit(_node, this, _section, showError, _hasChildrenMember) &&
            _session.CheckHostedTextLifetime(_node, _hasChildrenMember, _lifetime, showError);

        private bool Commit(bool? value, Action<string> showError)
        {
            if (!CanEdit(showError)) { return false; }
            bool committed = _session.EditValue(_node, _hasChildrenMember, _entry, this, _section, showError,
                () => ChangeHasChildren(_node, _entry, value), hosted: _lifetime);
            if (committed) { _observed = ReadBasis(); }
            Refresh();
            return committed;
        }

        private Basis ReadBasis() => new(_node.HasChildrenHint,
            (bool?)_session._document.Declaration(_node, _hasChildrenMember)?.Value, _node.HasChildrenRevision);

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(_node, this, _section)) { return; }
            if (_lifetime is not { } expected || !_session.HasCurrentHostedPlacement(_node, _hasChildrenMember, expected))
            {
                _state.Text = "Original tree membership retired.";
                return;
            }

            var state = new Presentation(ReadBasis(), _node.HasChildren, _node.Children.Count, _node.IsExpanded, HiddenByAncestor());
            if (_shown == state) { return; }
            _shown = state;
            _mode?.Observe(state.Basis.Local.HasValue);
            if (_defaultChoice is { } item) { item.Checked = !state.Basis.Local.HasValue; }
            _declaration.Text = state.Basis.Local.HasValue ? "Explicit: " + Caption(state.Basis.Local) : "Default";
            _saved.Visible = state.Basis.Local != state.Basis.Saved;
            if (_saved.Visible) { _saved.Text = "Saved: " + Caption(state.Basis.Saved); }
            string available = state.Expandable ? "Expandable" : "Not expandable";
            string expanded = state.Expanded ? "Expanded" : "Collapsed";
            string hidden = state.Hidden ? " Hidden by collapsed ancestor." : string.Empty;
            _state.Text = FormattableString.Invariant($"{available}. Children: {state.ChildCount}. {expanded}.{hidden}");
            PresentChoice(state.Basis.Local);
        }

        private bool HiddenByAncestor()
        {
            for (var parent = _node.Parent; parent is not null; parent = parent.Parent)
            {
                if (!parent.IsExpanded) { return true; }
            }
            return false;
        }

        private void PresentChoice(bool? local)
        {
            if (_choice is null) { return; }
            _choice.Text = Caption(local);
            _advertise!.Checked = local == true;
            _noHint!.Checked = local == false;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private static string Caption(bool? value) => value switch { true => "Advertise", false => "No hint", null => "Default" };

        private readonly record struct Basis(bool? Local, bool? Saved, int Revision);
        private readonly record struct Presentation(Basis Basis, bool Expandable, int ChildCount, bool Expanded, bool Hidden);
    }
}
