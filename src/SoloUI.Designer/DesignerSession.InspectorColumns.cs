using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private class InspectorColumns : StackPanel
    {
        private readonly Dictionary<Control, int> _rows = new(ReferenceEqualityComparer.Instance);

        protected override bool PaintsOnlyBackground => true;

        private const float _rowSpacing = 5;

        internal InspectorColumns()
        {
            Spacing = _rowSpacing;
            HorizontalAlignment = Alignment.Stretch;
        }

        internal void AddRow(string title, params Control[] editors)
        {
            var label = new Label { Text = title, ToolTipText = title, Trimming = Text.TextTrimming.CharacterEllipsis };
            Controls.Add(label);
            _rows.Add(label, editors.Length);
            foreach (var editor in editors) { Controls.Add(editor); }
        }

        private (SizeF Size, (long X, long Y) Origin, float Scale, int Attachment)? _arranged;

        protected override SizeF MeasureCore(SizeF available)
        {
            _arranged = null;
            if (!float.IsFinite(available.Width)) { return base.MeasureCore(available); }
            return new SizeF(available.Width, WalkRows(available.Width, arrange: false));
        }

        protected override void ArrangeCore(SizeF size)
        {
            // A draft can reflow its own section without moving or resizing any of its siblings.
            var placement = (size, LayoutPhysicalOrigin, Surface?.Scale ?? 1, Attachment);
            if (!IsLayoutDirty && _arranged == placement) { return; }
            WalkRows(size.Width, arrange: true);
            _arranged = placement;
        }

        private float WalkRows(float width, bool arrange)
        {
            float labelWidth = Math.Min(104, width * .43f);
            float y = 0;
            for (int index = 0; index < Controls.Count; index++)
            {
                var label = Controls[index];
                if (!_rows.TryGetValue(label, out int editors))
                {
                    if (label.Visible) { y += Place(label, 0, y, width, arrange) + _rowSpacing; }
                    continue;
                }

                float titleHeight = Place(label, 0, y, Math.Max(0, labelWidth - 8), arrange);
                float bottom = y;
                for (int end = index + editors; index < end;)
                {
                    var editor = Controls[++index];
                    if (editor.Visible) { bottom += Place(editor, labelWidth, bottom, width - labelWidth, arrange); }
                }
                y = Math.Max(y + titleHeight, bottom) + _rowSpacing;
            }
            return Math.Max(0, y - _rowSpacing);
        }

        private static float Place(Control child, float x, float y, float width, bool arrange)
        {
            if (!arrange) { child.Measure(new SizeF(width, float.PositiveInfinity)); }
            var height = child.DesiredSize.Height;
            if (arrange) { child.Arrange(new RectangleF(x, y, width, height)); }
            return height;
        }
    }
}
