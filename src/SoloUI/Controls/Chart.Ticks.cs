using System.Drawing;
using System.Globalization;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class ChartControl
{
    private sealed partial class Presentation
    {
        private static bool IsAutomaticNumeric(ChartAxis axis, ChartAxisOptions options) =>
            axis.Kind == ChartDomainKind.Numeric && axis.Scale == ChartScale.Linear && options.Format is null;

        private RectangleF ArrangeCartesianPlot(ChartProjection? projection)
        {
            var room = _cartesianRoom;
            bool horizontal = _chart._plot.Kind == ChartPlotKind.Bars;
            float gutter = horizontal ? 90 : 64;
            if (projection is { } axes && _chart.Surface?.TextRenderer is { } renderer)
            {
                var axis = horizontal ? axes.Domain : axes.Value;
                var options = horizontal ? _chart._options.DomainAxis : _chart._options.ValueAxis;
                double minimum = axis.Minimum.Number;
                double maximum = axis.Maximum.Number;
                double magnitude = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
                if (IsAutomaticNumeric(axis, options) && maximum - minimum < magnitude / 10_000)
                {
                    var culture = _chart._options.Culture;
                    var font = _chart.Font;
                    float first = MeasureTick(renderer, font, SoloFormat.Real(minimum, "G17", culture)).Width;
                    float last = MeasureTick(renderer, font, SoloFormat.Real(maximum, "G17", culture)).Width;
                    gutter = Math.Max(gutter, Math.Max(first, last) + 4 + 1 / _arrangedScale);
                }
            }
            TakeLeft(ref room, Math.Min(gutter, room.Width / 3));
            var plot = ChartGeometry.Snap(room, _arrangedScale);
            // Round the extent without coupling it to the moving top edge while the caption budget changes.
            plot.Height = LayoutRounding.LogicalEdge(LayoutRounding.PhysicalEdge(room.Height, _arrangedScale), _arrangedScale);
            return plot;
        }

        private void PrepareAutomaticTicks(ChartAxis axis, ChartAxisOptions options, double from, double to,
            bool horizontal, bool isDomain, CultureInfo? culture, float spacing, int limit)
        {
            if (_chart.Surface?.TextRenderer is not { } renderer) { return; }
            double minimum = axis.At(from).Number;
            double maximum = axis.At(to).Number;
            double zero = axis.Normalize(new(0d));
            bool includesZero = zero >= from && zero <= to;
            if (includesZero)
            {
                // Inverting a viewport endpoint can round past zero even though the projected origin lies on that edge.
                minimum = Math.Min(minimum, 0);
                maximum = Math.Max(maximum, 0);
            }
            var font = _chart.Font;
            if (limit > 1 && minimum < maximum)
            {
                float extent = horizontal ? _plotBounds.Width : _plotBounds.Height;
                double fraction = Math.Max(Math.Min(1d, spacing / (double)extent), 1d / (limit + 1));
                double span = maximum - minimum;
                double desired = double.IsFinite(span) ? span * fraction : maximum * fraction - minimum * fraction;
                if (desired > 0 && double.IsFinite(desired))
                {
                    var context = new AutomaticAxis(axis, options.ShowGrid, horizontal, isDomain, culture, renderer, font);
                    if (TryRoundedTicks(context, minimum, maximum, from, to, desired, limit)) { return; }
                }
            }

            double middle = from + (to - from) / 2;
            double value = includesZero ? 0d : axis.At(middle).Number;
            if (value == 0 && !includesZero) { return; }
            string text = FormatSingleTick(value, maximum - minimum, culture);
            float position = TickCoordinate(includesZero ? zero : middle, horizontal, isDomain);
            var bounds = FitTickLabel(renderer, font, text, position, horizontal);
            _ticks.Add(new(position, horizontal, options.ShowGrid, text, bounds));
        }

        private static string FormatSingleTick(double value, double span, CultureInfo? culture)
        {
            double magnitude = Math.Abs(value);
            if (!(span > 0 && span < magnitude)) { return SoloFormat.Real(value, "G4", culture); }
            // Keep useful precision at a large offset without displaying interpolation noise on short labels.
            int digits = Math.Clamp((int)Math.Ceiling(Math.Log10(magnitude) - Math.Log10(span)) + 2, 4, 17);
            return SoloFormat.Real(value, "G" + digits.ToString(CultureInfo.InvariantCulture), culture);
        }

        private bool TryRoundedTicks(AutomaticAxis context, double minimum, double maximum, double from, double to,
            double desired, int limit)
        {
            ReadOnlySpan<double> multiples = [1d, 2d, 2.5d, 5d];
            int exponent = (int)Math.Floor(Math.Log10(desired));
            int magnitude = (int)Math.Floor(Math.Log10(Math.Max(Math.Abs(minimum), Math.Abs(maximum))));
            int start = _ticks.Count;
            for (int tier = 0; tier < 3; tier++, exponent++)
            {
                double power = Math.Pow(10, exponent);
                foreach (double multiple in multiples)
                {
                    double step = multiple * power;
                    // The estimate picks a magnitude, not a minimum distance.
                    // Admit the useful rounded step when its actual text fits.
                    if (step <= 0 || !double.IsFinite(step)) { continue; }
                    double first = Math.Ceiling(double.BitDecrement(minimum / step));
                    double last = Math.Floor(double.BitIncrement(maximum / step));
                    double count = last - first + 1;
                    if (!double.IsFinite(count) || count < 2 || count > limit) { continue; }
                    int digits = 1 + magnitude - exponent + (multiple == 2.5 ? 1 : 0);
                    // Prefer fixed notation for offsets whose whole part fits in double's round-trip precision.
                    if (magnitude is >= 0 and < 17) { digits = Math.Max(digits, magnitude + 1); }
                    digits = Math.Clamp(digits, 1, 17);
                    if (AppendRoundedTicks(context, first, (int)count, step, digits, from, to)) { return true; }
                    _ticks.RemoveRange(start, _ticks.Count - start);
                }
            }
            return false;
        }

        private bool AppendRoundedTicks(AutomaticAxis context, double first, int count, double step, int digits, double from, double to)
        {
            string format = "G" + digits.ToString(CultureInfo.InvariantCulture);
            Tick? previous = null;
            for (int index = 0; index < count; index++)
            {
                double value = (first + index) * step;
                if (!double.IsFinite(value)) { return false; }
                double normalized = context.Axis.Normalize(new(value));
                if (normalized < from || normalized > to) { continue; }
                string text = SoloFormat.Real((value == 0 ? 0d : value), format, context.Culture);
                float position = TickCoordinate(normalized, context.Horizontal, context.IsDomain);
                var bounds = FitTickLabel(context.Renderer, context.Font, text, position, context.Horizontal);
                if (bounds.IsEmpty || previous is { } prior &&
                    (prior.Text == text || !HaveTickGap(prior.LabelBounds, bounds, context.Horizontal)))
                {
                    return false;
                }
                var tick = new Tick(position, context.Horizontal, context.Grid, text, bounds);
                _ticks.Add(tick);
                previous = tick;
            }
            return previous.HasValue;
        }

        private bool HaveTickGap(RectangleF a, RectangleF b, bool horizontal)
        {
            float gap = 2 / _arrangedScale;
            return horizontal
                ? Math.Max(a.Left, b.Left) - Math.Min(a.Right, b.Right) >= gap
                : Math.Max(a.Top, b.Top) - Math.Min(a.Bottom, b.Bottom) >= gap;
        }

        private RectangleF FitTickLabel(TextRenderer renderer, Font font, string text, float position, bool horizontal)
        {
            var size = MeasureTick(renderer, font, text);
            float left = _chart.Padding.Left;
            if (horizontal)
            {
                float right = _size.Width - _chart.Padding.Right;
                if (size.Width > right - left || size.Height > _horizontalTickHeight) { return default; }
                float x = Math.Clamp(position - size.Width / 2, left, Math.Max(left, right - size.Width));
                return new(x, _plotBounds.Bottom, size.Width, _horizontalTickHeight);
            }
            float side = _plotBounds.Left - 4;
            if (size.Width > side - left || size.Height > _plotBounds.Height) { return default; }
            float y = Math.Clamp(position - size.Height / 2, _plotBounds.Top,
                Math.Max(_plotBounds.Top, _plotBounds.Bottom - size.Height));
            return new(side - size.Width, y, size.Width, size.Height);
        }

        private SizeF MeasureTick(TextRenderer renderer, Font font, string text)
        {
            var extent = renderer.Measure(text, font, renderer.ShortcutOptions(font, float.PositiveInfinity));
            return new(extent.Width + 2 / _arrangedScale, extent.Height);
        }

        private readonly record struct AutomaticAxis(ChartAxis Axis, bool Grid, bool Horizontal, bool IsDomain,
            CultureInfo? Culture, TextRenderer Renderer, Font Font);
    }
}
