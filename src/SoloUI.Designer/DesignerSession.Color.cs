using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly List<ColorRow> _colorRows = [];

    private static bool IsColorMember(DesignMember member) =>
        (member.Name is nameof(Control.ForeColor) or nameof(Control.BackColor)) && Control.DesignInfo.Members.Contains(member) ||
        (member.Name is nameof(CheckBox.CheckedIconColor) or nameof(CheckBox.UncheckedIconColor)) &&
        CheckBox.DesignInfo.Members.Contains(member);

    private void AddColorProperty(Control target, DesignMember member, IDesignValue entry, StackPanel section)
    {
        var editor = new ColorEditor(member.Name);
        var row = new ColorRow(this, target, member, entry, section, editor);
        _colorRows.Add(row);
        BindInspectorCompletion(editor, row.ApplyAsync, () => editor.HasValueFocus, editor.Cancel, dirty: () => editor.IsDirty);
        AddInspectorPropertyRow(section, member.Name, editor, row.Mode);
    }

    private sealed class ColorRow
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly ColorEditor _editor;
        private readonly PropertyEditor _binding;
        private Basis _observed;
        private Basis _draftBasis;
        private int _request;

        internal ColorRow(DesignerSession session, Control target, DesignMember member, IDesignValue entry,
            StackPanel section, ColorEditor editor)
        {
            _session = session;
            _target = target;
            _member = member;
            _entry = entry;
            _section = section;
            _editor = editor;
            _binding = new CellPropertyEditor<Color>(new(editor, editor), liveText: false, draftRevision: null);
            Mode = new(member.Name, "Unset") { Change = unset => unset ? Reset() : ApplyAsync() };
            Present(Read(), acceptDraft: true);
        }

        internal InspectorValueMode Mode { get; }
        internal bool NeedsRefresh => IsCurrent && _observed != Read();
        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, _editor, _section);
        private bool CanEdit() => _session.CanEdit(_target, _binding, _section);

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (current != _observed) { Present(current, acceptDraft: !_editor.IsDirty); }
        }

        internal async ValueTask ApplyAsync()
        {
            int request = ++_request;
            if (!CanEdit()) { return; }
            var submitted = Read();
            if (submitted != _draftBasis)
            {
                ShowStale(submitted);
                return;
            }
            await _session.ApplyAsync(_target, _member, _entry, _binding, _section,
                () => request == _request && IsCurrent && Read() == submitted);
            if (request != _request || !IsCurrent) { return; }
            var current = Read();
            if (_editor.IsDirty && current != submitted) { ShowStale(current); }
            else { Refresh(); }
        }

        internal ValueTask Reset()
        {
            _request++;
            if (CanEdit() && _session.EditValue(_target, _member, _entry, _binding, _section, () => _entry.Reset(_target)))
            {
                Present(Read(), acceptDraft: true);
            }
            return default;
        }

        private void ShowStale(Basis current)
        {
            Present(current, acceptDraft: !_editor.IsDirty);
            _draftBasis = current;
            _editor.ErrorText = "The live color changed. Review the value and press Enter again.";
        }

        private void Present(Basis current, bool acceptDraft)
        {
            _observed = current;
            Mode.Observe(!current.Declared.IsEmpty);
            _editor.ShowLive(current.Effective.Color, current.Declared.Color);
            if (!acceptDraft) { return; }
            _draftBasis = current;
            _editor.Accept((current.Declared.IsEmpty ? current.Effective : current.Declared).Color);
        }

        private Basis Read() => new(
            new ColorValue((Color)_entry.Read(_target)!),
            new ColorValue(_entry.TryReadDeclared(_target, out var value) && value is Color declared ? declared : Color.Empty),
            _target.Attachment);

        private readonly record struct Basis(ColorValue Effective, ColorValue Declared, int Attachment);

        private readonly record struct ColorValue(bool IsEmpty, int Argb)
        {
            internal ColorValue(Color color) : this(color.IsEmpty, color.ToArgb()) { }

            internal Color Color => IsEmpty ? Color.Empty : Color.FromArgb(Argb);
        }
    }
}
