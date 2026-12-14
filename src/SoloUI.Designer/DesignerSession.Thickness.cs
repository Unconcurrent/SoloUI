using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly List<ThicknessRow> _thicknessRows = [];

    private static bool IsThicknessMember(DesignMember member) =>
        (member.Name is nameof(Control.Padding) or nameof(Control.Margin)) && Control.DesignInfo.Members.Contains(member);

    private void AddThicknessProperty(Control control, DesignMember member, IDesignValue entry, StackPanel section)
    {
        var editor = new ThicknessEditor { Name = "Property" + member.Name };
        var row = new ThicknessRow(this, control, member, entry, section, editor);
        _thicknessRows.Add(row);
        BindInspectorCompletion(editor, row.ApplyAsync, () => editor.HasValueFocus, editor.Cancel, dirty: () => editor.IsDirty);
        AddInspectorPropertyRow(section, member.Name, editor, row.Mode);
    }

    private sealed class ThicknessRow
    {
        private readonly DesignerSession _session;
        private readonly Control _control;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly ThicknessEditor _editor;
        private readonly PropertyEditor _binding;
        private Basis _observed;
        private Basis _presented;
        private int _request;

        internal ThicknessRow(DesignerSession session, Control control, DesignMember member, IDesignValue entry,
            StackPanel section, ThicknessEditor editor)
        {
            _session = session;
            _control = control;
            _member = member;
            _entry = entry;
            _section = section;
            _editor = editor;
            _binding = new CellPropertyEditor<Thickness>(new(editor, editor), liveText: false, draftRevision: null);
            Mode = new(member.Name, "Default") { Change = useDefault => useDefault ? Reset() : ApplyAsync() };
            _presented = _observed = Read();
            editor.Value = _presented.Effective;
            Mode.Observe(_presented.Declared);
        }

        internal InspectorValueMode Mode { get; }
        internal bool NeedsRefresh => IsCurrent && _observed != Read();

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (_observed == current) { return; }
            _observed = current;
            Mode.Observe(current.Declared);
            if (!_editor.IsDirty)
            {
                _presented = current;
                _editor.Accept(current.Effective);
            }
        }

        internal async ValueTask ApplyAsync()
        {
            int request = ++_request;
            if (!CanEdit()) { return; }
            var current = Read();
            if (current != _presented)
            {
                if (!_editor.IsDirty) { _editor.Accept(current.Effective); }
                _observed = _presented = current;
                Mode.Observe(current.Declared);
                _editor.ErrorText = "The live value changed. Review the draft and press Enter again.";
                return;
            }
            await _session.ApplyAsync(_control, _member, _entry, _binding, _section, () => request == _request);
            if (request == _request) { Refresh(); }
        }

        internal ValueTask Reset()
        {
            _request++;
            if (CanEdit() && _session.EditValue(_control, _member, _entry, _binding, _section, () => _entry.Reset(_control)))
            {
                _observed = _presented = Read();
                _editor.Value = _presented.Effective;
                Mode.Observe(_presented.Declared);
            }
            return default;
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_control, _editor, _section);

        private bool CanEdit() => _session.CanEdit(_control, _binding, _section);

        private Basis Read()
        {
            if (_entry.Read(_control) is not Thickness effective)
            {
                throw new InvalidOperationException("Expected an effective thickness.");
            }
            return new(effective, _entry.TryReadDeclared(_control, out _), _control.Attachment);
        }

        private readonly record struct Basis(Thickness Effective, bool Declared, int Attachment);
    }
}
