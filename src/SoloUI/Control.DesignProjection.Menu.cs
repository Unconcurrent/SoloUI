using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private MenuBar? _appendMenuBar;
        private float _appendTitleWidth;
        private Rectangle _appendTitleBounds;

        internal (DesignMoveGeometry Geometry, Rectangle Title)? BuildMenuTitleAppend(MenuBar bar, MenuItem specimen)
        {
            if (!bar.CanProjectTitleAppend || FindBoundary(bar, toolboxReflow: true) is not { Surface: { } surface } boundary ||
                surface.TextRenderer is not { } renderer)
            {
                return null;
            }

            _appendTitleWidth = specimen.MeasureToolboxTitle(bar, renderer);
            _appendMenuBar = bar;
            try
            {
                var geometry = BuildLayout(bar, bar.Location, null, rebaseAnchor: false, boundary, surface);
                return geometry is null || _appendTitleBounds.IsEmpty ? null : (geometry, _appendTitleBounds);
            }
            finally
            {
                _appendMenuBar = null;
                _appendTitleBounds = Rectangle.Empty;
            }
        }

        private bool TryArrangeMenuBar(MenuBar bar, Rectangle bounds)
        {
            if (bar == _appendMenuBar)
            {
                ArrangeMenuTitleAppend(bar, bounds);
                return true;
            }
            if (RequestedSize(bar) is null || !bar.CanProjectTitleAppend) { return false; }
            _ = ArrangeMenuTitles(bar, bounds);
            return true;
        }

        private float ArrangeMenuTitles(MenuBar bar, Rectangle bounds)
        {
            var size = LogicalSize(bounds);
            var origin = ((long)bounds.X, (long)bounds.Y);
            return bar.ArrangeTitles(size.Height, (child, slot) =>
            {
                if (_valid && child.Visible) { RecordBounds(child, PhysicalRectangle(child.ExactPlacement(slot), _scale, origin)); }
            });
        }

        private void ArrangeMenuTitleAppend(MenuBar bar, Rectangle bounds)
        {
            _bounds[bar] = bounds;
            var size = LogicalSize(bounds);
            var origin = ((long)bounds.X, (long)bounds.Y);
            float x = ArrangeMenuTitles(bar, bounds);
            _appendTitleBounds = PhysicalRectangle(new(x, 0, _appendTitleWidth, size.Height), _scale, origin);
        }
    }
}
