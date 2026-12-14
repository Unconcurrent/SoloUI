using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _panelThemeBackgroundMember =
        Panel.DesignInfo.Members.Single(member => member.Name == nameof(Panel.UseThemeBackground));
    private BooleanChoiceRow? _panelThemeBackgroundRow;

    private bool TryAddPanelThemeBackgroundRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || !ReferenceEquals(member, _panelThemeBackgroundMember) || owner is not Panel panel)
        {
            return false;
        }
        _panelThemeBackgroundRow = new(this, panel, member, entry, section, "No theme fill", "Use theme background");
        return true;
    }

    private void OnInspectorPanelThemeBackgroundChanged(Panel panel) => _panelThemeBackgroundRow?.RefreshOwner(panel);

    private PanelThemeDraft? BeginPanelThemeDraft(object owner, DesignMember member) =>
        ReferenceEquals(member, _panelThemeBackgroundMember) && owner is Panel panel ? new(this, panel) : null;

    private PanelThemeBasis ReadPanelThemeBasis(Panel panel) => new(panel.Attachment, panel.ThemeBackgroundRevision,
        _document.Declaration(panel, _panelThemeBackgroundMember));

    private readonly record struct PanelThemeBasis(int Attachment, int Revision, DesignDeclaration? Saved);

    private sealed class PanelThemeDraft(DesignerSession session, Panel panel)
    {
        private readonly int _attachment = panel.Attachment;
        private PanelThemeBasis _basis = session.ReadPanelThemeBasis(panel);

        internal int Attachment => _attachment;

        internal bool Refuse(PropertyEditor editor, bool resetting = false)
        {
            var current = session.ReadPanelThemeBasis(panel);
            if (current.Attachment != Attachment)
            {
                editor.ErrorText = _retiredObjectMessage;
                return true;
            }
            if (resetting || current == _basis) { return false; }
            _basis = current;
            editor.ErrorText = "The live or saved theme flag changed. Review the draft and Apply again.";
            return true;
        }

        internal void Accept() => _basis = session.ReadPanelThemeBasis(panel);
    }
}
