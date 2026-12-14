using System.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class ChartControl
{
    private sealed class PlotVisual(ChartControl chart) : VisualPart
    {
        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }
        public override void Prepare(PreparationContext context)
        {
            if (!context.IsPainting) { return; }
            chart.EnsureGeometry();
            chart._presentation.PreparePaint(context.PaintDamage);
        }
        public override void Paint(in PaintContext context) => chart._presentation.Paint(context);
    }

    private sealed partial class Presentation
    {
        private readonly List<Decoration> _chrome = [];
        private readonly List<Decoration> _legendDecorations = [];
        private readonly List<Decoration> _sectorDecorations = [];

        internal void PreparePaint(RectangleF damage)
        {
            _chrome.Clear();
            _legendDecorations.Clear();
            _sectorDecorations.Clear();
            var theme = _chart.EffectiveTheme;
            var background = _chart.BackColor;
            if (damage.IntersectsWith(_legendBounds)) { PrepareLegend(background); }
            if (_plotBounds.Width <= 0 || _plotBounds.Height <= 0) { return; }

            if (_chart._plot.Domain is not null) { PrepareAxes(theme); }
            if (!_geometry.HasData)
            {
                Caption(_chrome, _chart._options.EmptyText ?? Strings.ChartEmpty, _plotBounds);
                return;
            }
            if (damage.IntersectsWith(_plotBounds))
            {
                _geometry.PrepareSeriesPaint(background);
                foreach (var label in _labels)
                {
                    var pad = RectangleF.Inflate(label.Bounds, -2, -2);
                    if (pad.Width <= 0 || pad.Height <= 0) { continue; }
                    _sectorDecorations.Add(new(Primitive.RoundedFill, pad, theme.Popover));
                    Caption(_sectorDecorations, label.Text, pad, ink: theme.PopoverForeground);
                }
            }
        }

        internal void Paint(in PaintContext frame)
        {
            var context = new PaintContext(frame.Canvas, frame.Damage, _chart.EffectiveTheme, frame.State, frame.Font);
            var canvas = context.Canvas;
            var foreground = context.State == VisualState.Disabled ? context.StateTextColor(_chart.ForeColor) : _chart.ForeColor;
            DrawCaption(context, _chart._options.Title, _titleBounds, foreground, Alignment.Center);
            if (context.Damage.IntersectsWith(_legendBounds)) { Replay(_legendDecorations, context, foreground); }
            Replay(_chrome, context, foreground);
            if (_plotBounds.Width <= 0 || _plotBounds.Height <= 0)
            {
                PaintEmptyFocus(context, new RectangleF(PointF.Empty, _size));
                return;
            }

            if (!_geometry.HasData)
            {
                PaintEmptyFocus(context, _plotBounds);
                return;
            }

            if (context.Damage.IntersectsWith(_plotBounds))
            {
                using var clip = canvas.Clip(_plotBounds);
                _geometry.PaintSeries(canvas);
                PaintPointStates(context);
                Replay(_sectorDecorations, context, foreground);
            }
            if (_chart.IsEnabledInTree && _readoutLength != 0 && context.Damage.IntersectsWith(_readoutBounds))
            {
                canvas.DrawTransientCaption(_readoutCharacters.AsSpan(0, _readoutLength),
                    context.Font, _readoutBounds, foreground, _readoutLayout ??= new());
            }
        }

        private void PrepareLegend(Color background)
        {
            int count = _chart.LegendCount;
            for (int index = 0; index < count; index++)
            {
                var (key, text, explicitColor) = _chart.LegendEntry(index);
                var slot = LegendSlot(index);
                float side = Math.Min(10, Math.Min(slot.Width / 4, slot.Height));
                if (side <= 0) { continue; }
                var swatch = new RectangleF(slot.X, slot.Y + ((slot.Height - side) / 2), side, side);
                var color = ChartGeometry.DataColor(explicitColor, index, background);
                _legendDecorations.Add(new(_chart._hidden.Contains(key) ? Primitive.Outline : Primitive.Fill, swatch, color));
                if (_chart._legendButtons.Count != 0) { continue; }
                float inset = Math.Min(16, slot.Width / 4);
                var bounds = RectangleF.FromLTRB(slot.Left + inset, slot.Top, slot.Right, slot.Bottom);
                Caption(_legendDecorations, text, bounds, Alignment.Start);
            }
        }

        private void PrepareAxes(Theme theme)
        {
            foreach (var tick in _ticks)
            {
                if (tick.Grid)
                {
                    PointF first = tick.Horizontal ? new(tick.Position, _plotBounds.Top) : new(_plotBounds.Left, tick.Position);
                    PointF last = tick.Horizontal ? new(tick.Position, _plotBounds.Bottom) : new(_plotBounds.Right, tick.Position);
                    PrepareLine(first, last, theme.Border);
                }
                Caption(_chrome, tick.Text, tick.LabelBounds, tick.Horizontal ? Alignment.Center : Alignment.End);
            }
            _chrome.Add(new(Primitive.Outline, _plotBounds, theme.Border));
            Caption(_chrome, _chart._options.DomainAxis.Title, _domainCaption);
            Caption(_chrome, _chart._options.ValueAxis.Title, _valueCaption);
            if (!_chart._options.ShowBaseline) { return; }
            if (_chart._plot.ValueScale == ChartScale.Linear) { PrepareBaseline(0, theme.MutedForeground); }
            foreach (var series in _chart._plot.Data)
            {
                var source = series.Series;
                if (source.Kind == ChartSeriesKind.Area && source.Baseline != 0 && !_chart._hidden.Contains(source.Key))
                {
                    PrepareBaseline(source.Baseline, theme.MutedForeground);
                }
            }
        }

        private void PrepareBaseline(double value, Color ink)
        {
            double baseline = _geometry.Projection.Value.Normalize(new(value));
            if (baseline < _chart._viewport.ValueStart || baseline > _chart._viewport.ValueEnd) { return; }
            var first = _geometry.Projection.Project(_chart._viewport.DomainStart, baseline);
            var last = _geometry.Projection.Project(_chart._viewport.DomainEnd, baseline);
            PrepareLine(first, last, ink);
        }

        private void PrepareLine(PointF first, PointF last, Color ink) =>
            _chrome.Add(new(Primitive.Line, new(first, SizeF.Empty), ink, End: last));

        private static void Caption(List<Decoration> batch, string text, RectangleF bounds,
            Alignment alignment = Alignment.Center, Color? ink = null)
        {
            if (text.Length != 0 && bounds.Width > 0 && bounds.Height > 0)
            {
                batch.Add(new(Primitive.Caption, bounds, ink, text, alignment));
            }
        }

        private static void Replay(List<Decoration> batch, in PaintContext context, Color foreground)
        {
            var canvas = context.Canvas;
            foreach (var command in batch)
            {
                var bounds = command.Bounds;
                var ink = command.Ink ?? foreground;
                switch (command.Kind)
                {
                    case Primitive.Fill: canvas.FillRectangle(bounds, ink); break;
                    case Primitive.Outline: canvas.DrawRectangle(bounds, ink); break;
                    case Primitive.Line: canvas.DrawLine(bounds.Location, command.End, ink); break;
                    case Primitive.RoundedFill: canvas.FillRoundedRectangle(bounds, 3, ink); break;
                    case Primitive.Caption:
                        if (command.Text is { } text) { DrawCaption(context, text, bounds, ink, command.Alignment); }
                        break;
                }
            }
        }

        private static void DrawCaption(in PaintContext context, string text, RectangleF bounds, Color ink, Alignment alignment)
        {
            if (text.Length == 0 || bounds.Width <= 0 || bounds.Height <= 0 || !context.Damage.IntersectsWith(bounds)) { return; }
            context.Canvas.DrawString(text, context.Font, bounds, ink, alignment, Alignment.Center,
                trimming: TextTrimming.CharacterEllipsis);
        }

        private enum Primitive { Fill, Outline, Line, RoundedFill, Caption }

        private readonly record struct Decoration(Primitive Kind, RectangleF Bounds, Color? Ink, string? Text = null,
            Alignment Alignment = Alignment.Center, PointF End = default);

        private void PaintPointStates(in PaintContext context)
        {
            if (_chart._selected is { } selected && _geometry.TryMark(selected, out var selection))
            {
                _geometry.PaintSelection(context.Canvas, selection);
            }
            if (_geometry.NavigableCount == 0) { PaintEmptyFocus(context, _plotBounds); }
            else if (_chart._options.PointInteraction && _chart.HasKeyboardFocus)
            {
                _geometry.PaintMarkFocus(context.Canvas, FocusMark(_chart._focused));
            }
        }

        private void PaintEmptyFocus(in PaintContext context, RectangleF bounds)
        {
            if (!_chart._options.PointInteraction || !_chart.HasKeyboardFocus || bounds.Width <= 0 || bounds.Height <= 0) { return; }
            float width = Math.Min(24, bounds.Width);
            float height = Math.Min(2, bounds.Height);
            context.Canvas.FillRectangle(new(bounds.X + (bounds.Width - width) / 2, bounds.Top, width, height),
                context.Theme.Ring);
        }

    }
}
