using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _textAreaVisibleLines = TextAreaMember(nameof(TextArea.VisibleLines));
    private TextAreaLinesGeometry? _textAreaLinesGeometry;

    private bool TryAddTextAreaLinesRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not TextArea area || member != _textAreaVisibleLines) { return false; }
        AddTextAreaDraft(area, member, entry, section, TextArea.DefaultVisibleLines,
            _catalog.UsesStockIntegerEditor ? ParseVisibleLines : null);
        _textAreaLinesGeometry = new(this, area, section);
        return true;
    }

    private static int? ParseVisibleLines(string text) =>
        !text.Any(char.IsControl) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
            ? value : null;

    private sealed class TextAreaLinesGeometry : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly TextArea _area;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly Label _readout = new() { Name = "TextAreaLinesGeometry", Wrapping = TextWrapping.Wrap };
        private Heights _shown;

        internal TextAreaLinesGeometry(DesignerSession session, TextArea area, StackPanel section)
        {
            _session = session;
            _area = area;
            _section = section;
            _attachment = area.Attachment;
            Controls.Add(_readout);
            section.Controls.Add(this);
            Refresh();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_area, this, _section);

        internal bool NeedsRefresh => IsCurrent && Read() != _shown;

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            _shown = Read();
            string arranged = _shown.Arranged is float height ? height.ToString("R", CultureInfo.InvariantCulture) : "Unavailable";
            _readout.Text = FormattableString.Invariant($"Natural height: {_shown.Natural:R} · Arranged height: {arranged}");
        }

        private Heights Read() => new(_area.FieldHeight, HasSettledBounds() ? _area.Bounds.Height : null);

        private bool HasSettledBounds()
        {
            if (!_session.CanPublishTextAreaValue(_area, _attachment) || !_area.IsVisibleInTree ||
                _area.SettledAlignment == AlignmentArrangement.None) { return false; }

            for (Control? control = _area; control is not null; control = control.Parent)
            {
                if (control.IsLayoutDirty) { return false; }
            }
            return true;
        }

        private readonly record struct Heights(float Natural, float? Arranged);
    }
}
