using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Visuals;
using Font = SoloUI.Text.Font;

namespace SoloUI.ComponentShowcase.Pages;

internal static class DrawingPage
{
    internal static Control Create()
    {
        var curve = CreateCurve();
        DrawingSequence? drawing = null;
        Theme? preparedTheme = null;
        Font? preparedFont = null;
        PaintBox canvas = new() { Size = new(440, 280), BackColor = Color.Transparent };
        canvas.Paint += (object _, in PaintContext p) =>
        {
            if (drawing is null || !ReferenceEquals(preparedTheme, p.Theme) || preparedFont != p.Font)
            {
                preparedTheme = p.Theme;
                preparedFont = p.Font;
                drawing = CreateDrawing(p.Theme, p.Font, curve);
            }
            p.Canvas.DrawSequence(drawing);
            return default;
        };
        return new StackPanel
        {
            Padding = new(16),
            Spacing = 12,
            Controls = [new Label { Text = "PaintBox: gradients, curves, inside borders and analytic shadows" }, canvas,
                new Label { Text = "Composed shapes" }, new ComposedShapes()],
        };
    }

    internal static DrawingPath CreateCurve()
    {
        DrawingPath curve = new();
        curve.MoveTo(new(24, 162));
        curve.CubicTo(new(120, 68), new(180, 242), new(280, 150));
        return curve;
    }

    internal static DrawingSequence CreateDrawing(Theme theme, Font font, DrawingPath curve) => new(
        DrawingCommand.FillRoundedRectangle(new(12, 12, 180, 64), 12,
            new LinearGradient(new(12, 12), new(192, 76), theme.Primary, theme.Card)),
        DrawingCommand.DrawRoundedRectangle(new(12, 12, 180, 64), 12, theme.Border, 1),
        DrawingCommand.FillEllipse(new(220, 12, 96, 64), theme.Primary),
        DrawingCommand.DrawEllipse(new(328, 12, 96, 64), theme.Foreground, 2),
        DrawingCommand.DrawPath(curve, theme.Primary, 5, LineCap.Round, LineJoin.Round),
        DrawingCommand.DrawLine(new(20, 210), new(280, 210), theme.Border, 1),
        DrawingCommand.DrawRectangleShadow(new(320, 124, 90, 70), theme.PopoverShadow),
        DrawingCommand.FillRectangle(new(320, 124, 90, 70), theme.Popover),
        DrawingCommand.DrawString("Immediate drawing", font, new(20, 230, 400, 30), theme.Foreground));

    private sealed class ComposedShapes : Control
    {
        internal ComposedShapes()
        {
            var path = new DrawingPath();
            path.MoveTo(new(8, 32));
            path.LineTo(new(40, 4));
            path.LineTo(new(72, 32));
            path.Close();
            Composition.Add(new Shape(path) { DesiredSize = new(80, 40) }, CompositionLayer.Content);
            Composition.Add(new Line(new(0, 38), new(80, 38)), CompositionLayer.Content);
        }
    }
}
