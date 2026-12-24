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
        // Product rule: only the Linux tab bar takes the unused part of a terminal row, with any caption style.
        // On Windows and macOS it keeps one height, and the remainder stays below the rows.
        if (!OperatingSystem.IsLinux())
        {
            return Host?.Configuration.NativeCaption.FixedHeight == true ? captionFloor : resolvedHeight;
        }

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
        if (ReferenceEquals(root, pane))
        {
            float height = pane.GridHeightWithStatus(new(available.Width, available.Height - minimum));
            var rows = TerminalCellFit.Within(height, pane.CellHeight, scale, 512);
            return rows.Count is 0 or 512 ? minimum : minimum + height - rows.Extent;
        }

        // The panes get whole pixels. A caption above the band can end between two, and the band takes that fraction.
        int high = (int)Math.Floor((available.Height - minimum) * (double)scale + 0.001);
        var fit = TerminalCellFit.Within(HeightWithin(high), pane.CellHeight, scale, 512);
        if (fit.Count is 0 or 512) { return minimum; }

        // A shared band can only absorb part of a stacked pane's remainder. Keep the layout pane's whole rows.
        int low = Math.Max(0, high - Math.Max(0, (int)Math.Ceiling(pane.CellHeight * (double)scale) - 1));
        int target = LayoutRounding.PhysicalEdge(fit.Extent, scale);
        while (low < high)
        {
            int body = low + (high - low) / 2;
            if (LayoutRounding.PhysicalEdge(HeightWithin(body), scale) >= target) { high = body; }
            else { low = body + 1; }
        }
        return available.Height - LayoutRounding.LogicalEdge(high, scale);

        float HeightWithin(int body) =>
            ProjectPaneHeight(root, pane, new(available.Width, LayoutRounding.LogicalEdge(body, scale)), scale) ?? 0;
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
