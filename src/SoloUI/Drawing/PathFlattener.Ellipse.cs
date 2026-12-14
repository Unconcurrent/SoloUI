using System.Drawing;

namespace SoloUI.Drawing;

internal sealed partial class PathFlattener
{
    internal void BuildEllipse(RectangleF bounds, PhysicalPoint origin, float scale, double width)
    {
        SetOutputTransform(null);
        Edges.Clear();
        _vertices.Clear();
        _strokeCorners.Clear();
        _figures.Clear();
        if (bounds.Width == 0 || bounds.Height == 0) { return; }
        _strokeOrigin = origin;
        double rx = (double)bounds.Width * scale / 2;
        double ry = (double)bounds.Height * scale / 2;
        double x = ((double)bounds.X + (bounds.Width / 2d)) * scale;
        double y = ((double)bounds.Y + (bounds.Height / 2d)) * scale;
        if (origin.IsWide)
        {
            x = LayoutRounding.TranslatedEdge(bounds.X, bounds.Width / 2d, scale, origin.X);
            y = LayoutRounding.TranslatedEdge(bounds.Y, bounds.Height / 2d, scale, origin.Y);
            _strokeOrigin = default;
        }
        DevicePoint first = new(x + rx, y);
        _collectingStroke = true;
        try
        {
            StartStrokeFigure(first);
            _strokeFigureDrawn = true;
            _strokeCorners[_strokeFigureStart] = 0;
            DevicePoint bottom = new(x, y + ry);
            DevicePoint left = new(x - rx, y);
            DevicePoint top = new(x, y - ry);
            AddArc(first, bottom, new EllipticalArc(x, y, rx, ry, 1, 0, 0, Math.PI / 2));
            AddArc(bottom, left, new EllipticalArc(x, y, rx, ry, 1, 0, Math.PI / 2, Math.PI / 2));
            AddArc(left, top, new EllipticalArc(x, y, rx, ry, 1, 0, Math.PI, Math.PI / 2));
            AddArc(top, first, new EllipticalArc(x, y, rx, ry, 1, 0, 3 * Math.PI / 2, Math.PI / 2));
            FinishStrokeFigure(closed: true);
        }
        finally
        {
            _collectingStroke = false;
        }

        if (width > 0) { StrokeFigureEdges(_figures[0], width / 2, LineCap.Butt, LineJoin.Round); }
        else
        {
            for (int index = 0; index < _vertices.Count; index++)
            {
                AddStrokeEdge(_vertices[index], _vertices[(index + 1) % _vertices.Count]);
            }
        }

        Edges.Sort(static (left, right) => left.Top.CompareTo(right.Top));
    }
}
