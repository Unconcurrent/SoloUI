using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private static bool SupportsResponsiveProjection(Control control) => IsPlainPanel(control) || control is
            Toolbar { CanProjectToolbar: true } or GroupBox { CanProjectGroup: true } or StackPanel { CanProjectStack: true } or
            Grid { CanProjectTracks: true } or IGridCell or TabPage or SplitPane ||
            control is SplitView split && CanResizeStockSplit(split) || control is TabView tabs && CanResizeStockTabs(tabs);

        private float ReadProjectedAlignedHeight(Control control, float x, float width, Alignment? align) =>
            ProjectedAlignedHeight(control, x, width, ProjectedDesiredSize(control), align ?? control.HorizontalAlignment);

        private float ReadProjectedExactHeight(Control control, float x, float width) =>
            ProjectedExactHeight(control, x, width, ProjectedDesiredSize(control).Height);

        private float ProjectedExactHeight(Control control, float x, float width, float measuredHeight)
        {
            if ((RequestedSize(control) ?? control.Size).Height > 0 || !control.HasWidthDependentHeight || !float.IsFinite(width))
            {
                return measuredHeight;
            }
            var placement = control.ExactPlacement(new(x, 0, width, 0));
            return ProjectedResponsiveHeight(control, ResponsiveWidth(placement, _scale), measuredHeight);
        }

        private float ProjectedResponsiveHeight(Control control, float width, float fallback) => control switch
        {
            Panel panel when IsPlainPanel(panel) => ReadProjectedPanelHeight(panel, width),
            Toolbar { CanProjectToolbar: true } toolbar => toolbar.HeightForToolbarWidth(width, ProjectedDesiredSize),
            GroupBox { CanProjectGroup: true } group => group.HeightForGroupWidth(width, fallback, ReadProjectedAlignedHeight),
            StackPanel { CanProjectStack: true } stack => stack.HeightForStackWidth(width, ReadProjectedAlignedHeight),
            Grid { CanProjectTracks: true } grid => ReadProjectedGridHeight(grid, width),
            IGridCell cell => cell.HeightForCellWidth(width, fallback, ReadProjectedAlignedHeight),
            TabPage page when IsStockTabPage(page) => page.HeightForPageWidth(width, fallback, ReadProjectedAlignedHeight),
            TabView tabs when CanResizeStockTabs(tabs) => tabs.HeightForTabsWidth(width, fallback,
                ProjectedDesiredSize(tabs.DesignTrailingBand), ReadProjectedAlignedHeight),
            SplitView split when CanResizeStockSplit(split) => split.HeightForSplitWidth(width, fallback, ReadProjectedExactHeight),
            SplitPane pane => pane.HeightForPaneWidth(width, fallback, ReadProjectedAlignedHeight),
            _ => control.HeightForArrangedWidth(width, fallback),
        };

        private float ReadProjectedPanelHeight(Panel panel, float width)
        {
            var pass = new ResponsiveDockPass(this);
            return panel.HeightForPanelWidth(width, ref pass);
        }

        private float ReadProjectedGridHeight(Grid grid, float width)
        {
            var layout = RentGridLayout();
            try
            {
                grid.PlaceTracks(layout);
                var room = new SizeF(width, grid.SettledMeasureRoom.Height);
                var content = grid.SizeTracks(layout, room, grid.Padding, MeasureGridChild, ReadGridAlignedHeight);
                return grid.ProjectedDesiredSize(content).Height;
            }
            finally { ReturnGridLayout(layout); }
        }

        private float? ReadGridAlignedHeight(Control child, float x, float width, SizeF desired) =>
            child.HasWidthDependentHeight && (RequestedSize(child) ?? child.Size).Height <= 0
                ? ProjectedAlignedHeight(child, x, width, desired, child.HorizontalAlignment) : null;

        private readonly struct ResponsiveDockPass(DesignProjection projection) : DockAnchorLayout.IMeasurePass
        {
            public SizeF Measure(Control control, SizeF available) => projection.ProjectedDesiredSize(control);
            public bool UsesWidthDependentHeight(Control control) =>
                control.HasWidthDependentHeight && (projection.RequestedSize(control) ?? control.Size).Height <= 0;
            public float HeightForWidth(Control control, float x, float width, float height) =>
                projection.ProjectedExactHeight(control, x, width, height);
            public RectangleF AnchorPlacement(Control control, out SizeF parentSize) =>
                new DockPass(projection, default).AnchorPlacement(control, out parentSize);
        }
    }
}
