using System.Drawing;

namespace SoloUI.Controls;

public abstract partial class ChartControl
{
    private Presentation? _resizePresentation;
    private ulong _resizeInputRevision;

    internal bool CanProjectChart => CompositionIfAny?.Parts is [{ Part: PlotVisual }, { Part: PanBehavior }];

    internal void ArrangeResizeLegend(SizeF size, Action<Control, RectangleF> arrange)
    {
        if (_legendButtons.Count == 0) { return; }
        var picture = ResizePicture(size);
        for (int index = 0; index < _legendButtons.Count; index++)
        {
            arrange(_legendButtons[index], picture.LegendButtonBounds(index));
        }
    }

    internal bool PaintResizeLegend(Control control, in PaintContext context, SizeF chartSize, RectangleF bounds)
    {
        if (control is not LegendButton legend || context.Canvas.Text is not { } renderer) { return false; }
        var picture = ResizePicture(chartSize);
        legend.PaintDesignMove(context, renderer, bounds, picture.CompactLegend ? Alignment.Start : Alignment.Center);
        return true;
    }

    internal void PaintResize(in PaintContext context, RectangleF bounds)
    {
        // The projected chart has its own layout, hit grid and paint caches. Never arrange the authored control.
        var picture = ResizePicture(bounds.Size);
        picture.Refresh();
        picture.PrepareReadout(HoverMark(picture));
        picture.PreparePaint(context.Damage);
        PaintFrameBackground(context, bounds);
        picture.Paint(context);
    }

    private Presentation ResizePicture(SizeF size)
    {
        var picture = _resizePresentation ??= new(this);
        if (_resizeInputRevision != _presentation.InputRevision)
        {
            _resizeInputRevision = _presentation.InputRevision;
            picture.MarkDirty(dataChanged: true);
        }
        picture.Arrange(size);
        return picture;
    }

    private sealed partial class Presentation
    {
        private readonly ChartControl _chart;
        private readonly ChartGeometry _geometry = new();

        internal Presentation(ChartControl chart) => _chart = chart;
        private bool _extentDirty = true;
        private bool _geometryDirty = true;

        internal ChartGeometry Geometry => _geometry;
        internal ulong InputRevision { get; private set; }

        internal ChartMark FocusMark(ChartPointKey? focused) =>
            focused is { } key && _geometry.TryMark(key, out var mark) ? mark : _geometry.Navigate(0);

        internal void MarkDirty(bool dataChanged = false)
        {
            _geometryDirty = true;
            _extentDirty |= dataChanged;
            InputRevision++;
        }

        internal bool Refresh()
        {
            if (!_geometryDirty) { return false; }
            ChartProjection? projection = null;
            if (_chart._plot.Domain is { } domain)
            {
                if (_cartesianRoom is { Width: > 0, Height: > 0 })
                {
                    projection = _geometry.ResolveProjection(_chart._plot, domain, _chart._options, _chart._hidden, _extentDirty);
                }
                _plotBounds = ArrangeCartesianPlot(projection);
            }
            _geometry.Prepare(_chart._plot, _chart._options, _chart._viewport, _plotBounds,
                _chart._hidden, _extentDirty, _arrangedScale, projection);
            _extentDirty = _plotBounds.Width <= 0 || _plotBounds.Height <= 0;
            _geometryDirty = false;
            PrepareLabels();
            return true;
        }
    }
}
