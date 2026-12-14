using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

internal sealed partial class ChartGeometry
{
    private static readonly Color[] _lightColors =
    [
        Color.FromArgb(0x00, 0x69, 0xBA), Color.FromArgb(0xAB, 0x42, 0x13), Color.FromArgb(0x00, 0x77, 0x58),
        Color.FromArgb(0x83, 0x50, 0xB2), Color.FromArgb(0xB2, 0x32, 0x61), Color.FromArgb(0x76, 0x67, 0x00),
    ];

    private static readonly Color[] _darkColors =
    [
        Color.FromArgb(0x69, 0xB7, 0xFF), Color.FromArgb(0xFF, 0xA1, 0x71), Color.FromArgb(0x55, 0xCE, 0xA1),
        Color.FromArgb(0xC2, 0x9B, 0xF0), Color.FromArgb(0xF9, 0x94, 0xBC), Color.FromArgb(0xDD, 0xCF, 0x59),
    ];

    private readonly DrawingPath _markerPath = new();

    internal int SectorCount => _plot.Domain is null ? _layerCount : 0;

    internal (int Slice, PointF Position, double Proportion) SectorLabel(int index)
    {
        var layer = _layers[index];
        return (layer.Index, layer.LabelPoint, layer.Proportion);
    }

    internal static Color DataColor(Color color, int index, Color background)
    {
        if (!color.IsEmpty) { return color; }
        int brightness = (background.R * 3) + (background.G * 6) + background.B;
        var colors = brightness < 1280 ? _darkColors : _lightColors;
        return colors[index % colors.Length];
    }

    internal void PrepareSeriesPaint(Color background)
    {
        for (int index = 0; index < _layerCount; index++)
        {
            var layer = _layers[index];
            layer.PaintColor = DataColor(layer.Color, layer.Index, background);
            if (layer.HasArea && layer.Style is { } style)
            {
                layer.AreaPaintColor = Color.FromArgb((int)MathF.Round(layer.PaintColor.A * style.AreaOpacity), layer.PaintColor);
            }
        }
    }

    internal void PaintSeries(Canvas canvas)
    {
        for (int index = 0; index < _layerCount; index++)
        {
            var layer = _layers[index];
            var color = layer.PaintColor;
            if (layer.SectorMark >= 0) { canvas.FillPath(layer.Sector, color); }
            else if (layer.Style is { } style) { PaintSeries(canvas, layer, style, color); }
            else
            {
                foreach (int indexInPlot in layer.Marks)
                {
                    var mark = _points[indexInPlot];
                    canvas.FillRectangle(mark.Bounds, ResolveMarkColor(mark, color));
                }
            }
        }
    }

    private static Color ResolveMarkColor(ChartMark mark, Color series) =>
        mark.BarColor.IsEmpty ? series : mark.BarColor;

    private void PaintSeries(Canvas canvas, Layer layer, ChartSeriesStyle style, Color color)
    {
        if (layer.HasArea)
        {
            canvas.FillPath(layer.Area, layer.AreaPaintColor, FillRule.EvenOdd);
        }
        if (layer.HasStroke)
        {
            canvas.DrawPath(layer.Stroke, color, layer.StrokeWidth, LineCap.Round, LineJoin.Round);
        }
        if (layer.Marker == ChartMarker.None) { return; }
        foreach (int index in layer.Marks)
        {
            DrawMarker(canvas, layer.Marker, _points[index].Anchor, layer.MarkerRadius, color, style.MarkerOutline);
        }
    }

    private void DrawMarker(Canvas canvas, ChartMarker marker, PointF point, float radius, Color fill, Color outline)
    {
        var bounds = Centered(point, radius);
        switch (marker)
        {
            case ChartMarker.Circle:
                canvas.FillEllipse(bounds, fill);
                if (!outline.IsEmpty)
                {
                    float width = Math.Min(1, radius);
                    canvas.DrawEllipse(Centered(point, radius - (width / 2)), outline, width);
                }
                break;
            case ChartMarker.Square:
                canvas.FillRectangle(bounds, fill);
                if (!outline.IsEmpty) { canvas.DrawRectangle(bounds, outline); }
                break;
            default:
                DrawPolygonMarker(canvas, marker, point, radius, fill, outline);
                break;
        }
    }

    private void DrawPolygonMarker(Canvas canvas, ChartMarker marker, PointF point, float radius, Color fill, Color outline)
    {
        _markerPath.Clear();
        AppendMarkerPolygon(marker, point, radius);
        canvas.FillPath(_markerPath, fill);
        if (outline.IsEmpty) { return; }
        bool triangle = marker == ChartMarker.Triangle;
        float inradius = triangle ? (2 * radius) / (1 + MathF.Sqrt(5)) : radius / MathF.Sqrt(2);
        if (inradius > 1)
        {
            float fraction = 1 / inradius;
            if (triangle) { point.Y += (radius - inradius) * fraction; }
            AppendMarkerPolygon(marker, point, radius * (1 - fraction));
        }
        canvas.FillPath(_markerPath, outline, FillRule.EvenOdd);
    }

    private void AppendMarkerPolygon(ChartMarker marker, PointF point, float radius)
    {
        var bounds = Centered(point, radius);
        _markerPath.MoveTo(new(point.X, bounds.Top));
        if (marker == ChartMarker.Triangle)
        {
            _markerPath.LineTo(new(bounds.Right, bounds.Bottom));
            _markerPath.LineTo(new(bounds.Left, bounds.Bottom));
        }
        else
        {
            _markerPath.LineTo(new(bounds.Right, point.Y));
            _markerPath.LineTo(new(point.X, bounds.Bottom));
            _markerPath.LineTo(new(bounds.Left, point.Y));
        }
        _markerPath.Close();
    }
}
