using System.Drawing;
using SoloUI.Controls;
using SoloUI.Visuals;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class AnchorDiagram : Panel
    {
        private static readonly (Edges Edge, int Column, int Row)[] _positions =
        [
            (Edges.Top, 1, 0), (Edges.Left, 0, 1), (Edges.Right, 2, 1), (Edges.Bottom, 1, 2),
        ];

        private readonly Box _outline = new() { Fill = Color.Transparent, Border = true, CornerRadius = 0 };

        internal AnchorDiagram(Action<Edges, bool> changed)
        {
            Name = "PropertyAnchor";
            HorizontalAlignment = Alignment.Start;
            Composition.Add(_outline, CompositionLayer.Content);
            foreach (var (edge, _, _) in _positions)
            {
                var toggle = new ToggleButton
                {
                    Name = "Anchor" + edge,
                    Text = edge.ToString()[..1],
                    ToolTipText = edge.ToString(),
                    Padding = Thickness.Zero,
                };
                toggle.Click += (_, _) =>
                {
                    changed(edge, toggle.Checked);
                    return default;
                };
                Controls.Add(toggle);
            }
        }

        internal void SetEdges(Edges mask)
        {
            for (int index = 0; index < _positions.Length; index++)
            {
                ((ToggleButton)Controls[index]).Checked = (mask & _positions[index].Edge) != 0;
            }
        }

        protected override SizeF MeasureCore(SizeF available)
        {
            float side = Math.Min(72, Math.Min(available.Width, available.Height));
            foreach (var button in Controls) { button.Measure(new(side / 3, side / 3)); }
            return new(side, side);
        }

        protected override void ArrangeCore(SizeF size)
        {
            float cell = CellSide(size);
            for (int index = 0; index < _positions.Length; index++)
            {
                var (_, column, row) = _positions[index];
                Controls[index].ArrangeExact(new(column * cell, row * cell, cell, cell));
            }
        }

        private protected override void ArrangeComposition(SizeF size)
        {
            float cell = CellSide(size);
            var inset = new RectangleF(cell / 2, cell / 2, cell * 2, cell * 2);
            _outline.ArrangedSize = inset.Size;
            _outline.Arrange(inset);
        }

        private static float CellSide(SizeF size) => Math.Min(size.Width, size.Height) / 3;
    }
}
