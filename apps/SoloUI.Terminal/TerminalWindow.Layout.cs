using System.Drawing;
using SoloUI.Controls;
using SoloUI.Controls.Terminal;
using SoloUI.Drawing;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private const float _captionMinimumScale = 0.8f;

    private float FitTerminalBand(SizeF available, float resolvedHeight, float captionFloor)
    {
        if (OperatingSystem.IsMacOS() && Host?.Configuration.NativeCaption.FixedHeight == true) { return captionFloor; }

        var page = _tabs.SelectedPage;
        if (page is not null && !_titles.TryGetValue(page, out _))
        {
            var previous = LastTerminal is { } origin ? OwningTitlePage(origin) : null;
            page = previous is not null && _titles.TryGetValue(previous, out _) ? previous :
                _tabs.Pages.FirstOrDefault(candidate => _titles.TryGetValue(candidate, out _));
        }
        if (page?.Content is not { } root) { return resolvedHeight; }
        // Tree order keeps the shared band independent of focus and per-pane zoom changes elsewhere.
        var pane = Panes(root).FirstOrDefault(candidate => VisibleWithin(candidate, root));
        if (pane is null) { return resolvedHeight; }

        float scale = Surface?.Scale ?? 1;
        float minimum = Math.Min(available.Height,
            LayoutRounding.CeilingSize(Math.Max(captionFloor, (_captionMinimumScale * 0.6f) * resolvedHeight), scale));
        int low = LayoutRounding.PhysicalEdge(minimum, scale);
        float heightAtMinimum = ProjectPaneHeight(root, pane, new(available.Width, available.Height - minimum), scale) ?? 0;
        var fit = TerminalCellFit.Within(heightAtMinimum, pane.CellHeight, scale, 512);
        if (fit.Count == 0 || fit.Count == 512) { return minimum; }
        if (ReferenceEquals(root, pane)) { return minimum + heightAtMinimum - fit.Extent; }

        // A shared band can only absorb part of a stacked pane's remainder. Keep the layout pane's whole rows.
        int high = Math.Min(LayoutRounding.PhysicalEdge(available.Height, scale),
            low + Math.Max(0, (int)Math.Ceiling(pane.CellHeight * (double)scale) - 1));
        int target = LayoutRounding.PhysicalEdge(fit.Extent, scale);
        while (low < high)
        {
            int band = low + (high - low + 1) / 2;
            float body = available.Height - LayoutRounding.LogicalEdge(band, scale);
            float height = ProjectPaneHeight(root, pane, new(available.Width, body), scale) ?? 0;
            if (LayoutRounding.PhysicalEdge(height, scale) >= target) { low = band; }
            else { high = band - 1; }
        }
        return LayoutRounding.LogicalEdge(low, scale);
    }

    private static float? ProjectPaneHeight(Control root, TerminalView target, SizeF size, float scale)
    {
        if (ReferenceEquals(root, target)) { return target.GridHeightWithStatus(size); }
        if (root is not SplitView split) { return null; }
        var padding = split.Padding;
        var room = padding.Inset(size);
        var origin = new PointF(padding.Left, padding.Top);
        if (split.SingleShownPane is { } only) { return ProjectSlot(only, new RectangleF(origin, room)); }

        var placement = split.ReadPanePlacement(room, origin);
        return ProjectSlot(split.DesignPane(first: true), placement.First) ?? ProjectSlot(split.DesignPane(first: false), placement.Second);

        float? ProjectSlot(SplitPane pane, RectangleF slot)
        {
            if (pane.Slot.Content is not { Visible: true } child) { return null; }
            var edges = PixelGeometry.RoundBounds(pane.ContentPlacement(slot), new PhysicalPoint(0, 0), scale);
            var snapped = new SizeF(LayoutRounding.LogicalEdge(edges.Right - edges.Left, scale),
                LayoutRounding.LogicalEdge(edges.Bottom - edges.Top, scale));
            return ProjectPaneHeight(child, target, snapped, scale);
        }
    }

}
