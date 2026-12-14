using System.Drawing;
using System.Globalization;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class ChartControl
{
    private readonly List<LegendButton> _legendButtons = [];

    private int LegendCount => _options.Legend == ChartLegendPlacement.Hidden ? 0
        : _plot.Domain is null ? _plot.Slices.Count : _plot.Series.Count;

    private (string Key, string Label, Color Color) LegendEntry(int index)
    {
        if (_plot.Domain is null)
        {
            var slice = _plot.Slices[index];
            return (slice.Key, slice.Label, slice.Color);
        }
        var series = _plot.Series[index];
        return (series.Key, series.Label, series.Style.Color);
    }

    private void UpdateLegendControls()
    {
        int count = _options.InteractiveLegend ? LegendCount : 0;
        bool same = count == _legendButtons.Count;
        for (int index = 0; same && index < count; index++)
        {
            same = _legendButtons[index].Key == LegendEntry(index).Key;
        }
        if (!same)
        {
            foreach (var button in _legendButtons)
            {
                RemovePart(button);
                button.Dispose();
            }
            _legendButtons.Clear();
            for (int index = 0; index < count; index++)
            {
                var button = new LegendButton(this, LegendEntry(index).Key);
                _legendButtons.Add(button);
                AddPart(button, above: true);
            }
        }
        for (int index = 0; index < count; index++) { _legendButtons[index].Text = LegendEntry(index).Label; }
    }

    private void ArrangeLegendButtons()
    {
        for (int index = 0; index < _legendButtons.Count; index++)
        {
            var button = _legendButtons[index];
            button.AlignLegendCaption(_presentation.CompactLegend);
            var bounds = _presentation.LegendButtonBounds(index);
            button.SetPresentationHidden(bounds.Width <= 0 || bounds.Height <= 0);
            button.Measure(bounds.Size);
            button.ArrangeAligned(bounds, Alignment.Stretch, Alignment.Stretch);
        }
    }

    private void ToggleLegend(string key)
    {
        if (!_hidden.Remove(key)) { _hidden.Add(key); }
        _presentation.MarkDirty(dataChanged: true);
        Invalidate(Affects.Paint);
        if (_selected is { } selected && !IsEligible(selected)) { SelectPoint(null); }
    }

    private sealed class LegendButton : Button
    {
        private readonly ChartControl _chart;

        internal LegendButton(ChartControl chart, string key) : base(typeof(LegendButton), typeof(LegendButton))
        {
            _chart = chart;
            Key = key;
            Style = ButtonStyle.Ghost;
            Margin = Thickness.Zero;
            Padding = Thickness.Zero;
            Cursor = Cursor.Hand;
            SelectionBoundary = TextSelectionBoundary.Disabled;
        }

        internal string Key { get; }

        internal void AlignLegendCaption(bool compact) => AlignCaption(compact ? Alignment.Start : Alignment.Center);

        protected override ValueTask OnClick(ActivationEventArgs e)
        {
            _chart.ToggleLegend(Key);
            return default;
        }
    }

    private sealed partial class Presentation
    {
        private readonly List<Tick> _ticks = [];
        private readonly List<LabelEntry> _labels = [];
        private SizeF _size;
        private RectangleF _plotBounds;
        internal RectangleF PlotBounds => _plotBounds;
        private RectangleF _cartesianRoom;
        private Font? _labelFont;
        private float _horizontalTickHeight;
        private RectangleF _titleBounds;
        private RectangleF _readoutBounds;
        internal RectangleF ReadoutBounds => _readoutBounds;
        private RectangleF _domainCaption;
        private RectangleF _valueCaption;
        private RectangleF _legendBounds;
        private bool _verticalLegend;
        private float _lineHeight;
        private float _arrangedScale = 1;

        internal void Arrange(SizeF size)
        {
            var previousSize = _size;
            _size = size;
            float previousLineHeight = _lineHeight;
            var padding = _chart.Padding;
            var room = new RectangleF(new(padding.Left, padding.Top), padding.Inset(size));
            _lineHeight = _chart.EffectiveTheme.Metrics.ControlHeight;
            _verticalLegend = _chart._options.Legend is ChartLegendPlacement.Left or ChartLegendPlacement.Right;
            bool cartesian = _chart._plot.Domain is not null;
            var font = _chart.Font;
            float line = _chart.Surface?.TextRenderer?.ShortcutOptions(font, float.PositiveInfinity).LineHeight ?? _lineHeight;
            float band = cartesian ? CaptionBand(room.Height, line) : _lineHeight;
            CompactLegend = band < _lineHeight;
            var previousReadout = _readoutBounds;
            // In a tiny Cartesian client, retain the interactive band before the captions can consume the remaining room.
            bool reserveLegendFirst = cartesian && !_verticalLegend && _chart.LegendCount > 0 &&
                room.Height < band * CaptionCount() + _lineHeight;
            _legendBounds = reserveLegendFirst ? ArrangeLegend(ref room) : default;
            _titleBounds = _chart._options.Title.Length > 0 ? TakeTop(ref room, band) : default;
            _readoutBounds = _chart._options.PointInteraction ? TakeBottom(ref room, band) : default;
            if (!reserveLegendFirst && _chart.LegendCount != 0) { _legendBounds = ArrangeLegend(ref room); }

            _domainCaption = default;
            _valueCaption = default;
            var previousRoom = _cartesianRoom;
            float previousTickHeight = _horizontalTickHeight;
            if (cartesian) { ArrangeAxes(ref room, band, line); }
            _cartesianRoom = cartesian ? room : default;
            float scale = _chart.Surface?.Scale ?? 1;
            var plot = cartesian ? _plotBounds : ChartGeometry.Snap(room, scale);
            if (previousSize != size || _plotBounds != plot || previousRoom != _cartesianRoom ||
                previousLineHeight != _lineHeight || previousTickHeight != _horizontalTickHeight ||
                PaintMetricsChanged(scale, font, previousReadout))
            {
                _arrangedScale = scale;
                _plotBounds = plot;
                _labelFont = font;
                _geometryDirty = true;
            }
        }

        private bool PaintMetricsChanged(float scale, Font font, RectangleF previousReadout) =>
            scale != _arrangedScale || font != _labelFont || previousReadout != _readoutBounds;

        internal bool CompactLegend { get; private set; }

        internal RectangleF LegendButtonBounds(int index)
        {
            var slot = LegendSlot(index);
            float swatch = Math.Min(16, slot.Width / 4);
            return RectangleF.FromLTRB(slot.Left + swatch, slot.Top, slot.Right, slot.Bottom);
        }

        private float CaptionBand(float height, float line)
        {
            int count = CaptionCount();
            if (count == 0 || line >= _lineHeight) { return _lineHeight; }
            float legend = !_verticalLegend && _chart.LegendCount != 0 ? _lineHeight : 0;
            // At a four-line plot, the tick gutter is the smaller of a quarter of the room and ControlHeight.
            float desired = Math.Min(line * (16f / 3), line * 4 + _lineHeight);
            return Math.Clamp((height - legend - desired) / count, line, _lineHeight);
        }

        private int CaptionCount() => (_chart._options.Title.Length == 0 ? 0 : 1) + (_chart._options.PointInteraction ? 1 : 0) +
            (_chart._options.DomainAxis.Title.Length == 0 ? 0 : 1) + (_chart._options.ValueAxis.Title.Length == 0 ? 0 : 1);

        private RectangleF ArrangeLegend(ref RectangleF room)
        {
            if (_verticalLegend)
            {
                float width = Math.Min(room.Width * 0.32f, 160);
                return _chart._options.Legend == ChartLegendPlacement.Left ? TakeLeft(ref room, width) : TakeRight(ref room, width);
            }
            return _chart._options.Legend == ChartLegendPlacement.Top ? TakeTop(ref room, _lineHeight) : TakeBottom(ref room, _lineHeight);
        }

        private RectangleF LegendSlot(int index)
        {
            int count = _chart.LegendCount;
            if (count == 0) { return default; }
            if (_verticalLegend)
            {
                float height = Math.Min(_lineHeight, _legendBounds.Height / count);
                return new(_legendBounds.Left, _legendBounds.Top + (height * index), _legendBounds.Width, height);
            }
            float width = _legendBounds.Width / count;
            return new(_legendBounds.Left + (width * index), _legendBounds.Top, width, _legendBounds.Height);
        }

        private void ArrangeAxes(ref RectangleF room, float band, float line)
        {
            bool horizontal = _chart._plot.Kind == ChartPlotKind.Bars;
            var topAxis = horizontal ? _chart._options.DomainAxis : _chart._options.ValueAxis;
            var bottomAxis = horizontal ? _chart._options.ValueAxis : _chart._options.DomainAxis;
            var top = topAxis.Title.Length > 0 ? TakeTop(ref room, band) : default;
            var bottom = bottomAxis.Title.Length > 0 ? TakeBottom(ref room, band) : default;
            _domainCaption = horizontal ? top : bottom;
            _valueCaption = horizontal ? bottom : top;
            float tickHeight = Math.Max(Math.Min(line, room.Height / 2), room.Height / 4);
            _horizontalTickHeight = TakeBottom(ref room, Math.Min(Math.Max(_lineHeight, line), tickHeight)).Height;
        }

        private void PrepareLabels()
        {
            _ticks.Clear();
            _labels.Clear();
            if (_plotBounds.IsEmpty || _plotBounds.Width <= 0 || _plotBounds.Height <= 0) { return; }
            var culture = _chart._options.Culture ?? CultureInfo.CurrentCulture;
            if (_chart._plot.Domain is { } domain)
            {
                var projection = _geometry.Projection;
                var viewport = _chart._viewport;
                PrepareTicks(domain, projection.Domain, _chart._options.DomainAxis,
                    viewport.DomainStart, viewport.DomainEnd, true, culture);
                PrepareTicks(domain, projection.Value, _chart._options.ValueAxis,
                    viewport.ValueStart, viewport.ValueEnd, false, culture);
            }
            else if (_chart._options.SliceLabels != ChartSliceLabels.None) { PrepareSectorLabels(culture); }
        }

        private void PrepareTicks(ChartDomain domain, ChartAxis axis, ChartAxisOptions options,
            double from, double to, bool isDomain, CultureInfo culture)
        {
            bool horizontal = isDomain != _geometry.Projection.Horizontal;
            float extent = horizontal ? _plotBounds.Width : _plotBounds.Height;
            float spacing = horizontal ? (axis.Kind == ChartDomainKind.Calendar ? 120 : 75) : _lineHeight;
            bool automatic = IsAutomaticNumeric(axis, options);
            int slots = (int)Math.Min(20, extent / spacing);
            // Numeric tick spacing budgets intervals. Two intervals may hold three labels.
            int limit = Math.Clamp(slots + (automatic ? 1 : 0), 1, options.Ticks == 0 ? 20 : options.Ticks);
            if (automatic)
            {
                PrepareAutomaticTicks(axis, options, from, to, horizontal, isDomain, culture, spacing, limit);
                return;
            }
            if (axis.Kind == ChartDomainKind.Category)
            {
                int first = Math.Max(0, (int)Math.Ceiling(axis.At(from).Number));
                int last = Math.Min(domain.Categories.Count - 1, (int)Math.Floor(axis.At(to).Number));
                int stride = Math.Max(1, (int)Math.Ceiling(((double)last - first + 1) / limit));
                for (int index = first; index <= last; index += stride)
                {
                    AddTick(domain, axis, options, new(index), axis.Normalize(new(index)), horizontal, isDomain, culture, spacing);
                }
                return;
            }
            for (int index = 0; index < limit; index++)
            {
                double fraction = limit == 1 ? 0.5 : (double)index / (limit - 1);
                double normalized = from + ((to - from) * fraction);
                AddTick(domain, axis, options, axis.At(normalized), normalized, horizontal, isDomain, culture, spacing);
            }
        }

        private void AddTick(ChartDomain domain, ChartAxis axis, ChartAxisOptions options, ChartPosition position,
            double normalized, bool horizontal, bool isDomain, CultureInfo culture, float spacing)
        {
            float coordinate = TickCoordinate(normalized, horizontal, isDomain);
            string text = axis.Format(position, domain, options, culture, _chart._options.DisplayTimeZone);
            float paddingLeft = _chart.Padding.Left;
            float left = Math.Max(paddingLeft, coordinate - spacing / 2);
            float right = Math.Min(_size.Width - _chart.Padding.Right, coordinate + spacing / 2);
            var bounds = horizontal ? new RectangleF(left, _plotBounds.Bottom, Math.Max(0, right - left), _horizontalTickHeight)
                : new RectangleF(paddingLeft, coordinate - _lineHeight / 2, _plotBounds.Left - paddingLeft - 4, _lineHeight);
            _ticks.Add(new(coordinate, horizontal, options.ShowGrid, text, bounds));
        }

        private float TickCoordinate(double normalized, bool horizontal, bool isDomain)
        {
            var projection = _geometry.Projection;
            PointF point = isDomain ? projection.Project(normalized, 0) : projection.Project(0, normalized);
            return horizontal ? point.X : point.Y;
        }

        private void PrepareSectorLabels(CultureInfo culture)
        {
            float width = Math.Min(96, _plotBounds.Width / 3);
            int limit = (int)Math.Clamp(_plotBounds.Width / 45 * (_plotBounds.Height / _lineHeight), 1, 80);
            for (int index = 0; index < _geometry.SectorCount && _labels.Count < limit; index++)
            {
                var (sliceIndex, position, share) = _geometry.SectorLabel(index);
                var slice = _chart._plot.Slices[sliceIndex];
                var bounds = RectangleF.Intersect(_plotBounds,
                    new(position.X - (width / 2), position.Y - (_lineHeight / 2), width, _lineHeight));
                if (OverlapsLabel(bounds)) { continue; }
                string text = _chart._options.SliceLabels switch
                {
                    ChartSliceLabels.Category => slice.Label,
                    ChartSliceLabels.Value => slice.Value.ToString(_chart._options.ValueAxis.Format ?? "G4", culture),
                    _ => share.ToString("P1", culture),
                };
                _labels.Add(new(text, bounds));
            }
        }

        private bool OverlapsLabel(RectangleF bounds)
        {
            foreach (var entry in _labels) { if (entry.Bounds.IntersectsWith(bounds)) { return true; } }
            return false;
        }

        private static RectangleF TakeTop(ref RectangleF room, float height)
        {
            height = Math.Min(room.Height, height);
            var result = new RectangleF(room.X, room.Y, room.Width, height);
            room = RectangleF.FromLTRB(room.Left, result.Bottom, room.Right, room.Bottom);
            return result;
        }

        private static RectangleF TakeBottom(ref RectangleF room, float height)
        {
            height = Math.Min(room.Height, height);
            var result = new RectangleF(room.X, room.Bottom - height, room.Width, height);
            room.Height -= height;
            return result;
        }

        private static RectangleF TakeLeft(ref RectangleF room, float width)
        {
            var result = new RectangleF(room.X, room.Y, width, room.Height);
            room = RectangleF.FromLTRB(result.Right, room.Top, room.Right, room.Bottom);
            return result;
        }

        private static RectangleF TakeRight(ref RectangleF room, float width)
        {
            var result = new RectangleF(room.Right - width, room.Y, width, room.Height);
            room.Width -= width;
            return result;
        }

        private readonly record struct Tick(float Position, bool Horizontal, bool Grid, string Text, RectangleF LabelBounds);
        private readonly record struct LabelEntry(string Text, RectangleF Bounds);

    }
}
