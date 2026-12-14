namespace SoloUI.Controls.Terminal;

internal readonly record struct TerminalCellFit(int Count, float Extent)
{
    internal static TerminalCellFit Within(float available, float cell, float scale, int maximum)
    {
        int pixels = LayoutRounding.PhysicalEdge(Math.Max(0, available), scale);
        int count = (int)Math.Min(maximum, pixels / ((double)scale * cell));
        while (count < maximum && Edge(count + 1) <= pixels) { count++; }
        while (count > 0 && Edge(count) > pixels) { count--; }
        return new(count, LayoutRounding.LogicalEdge(Edge(count), scale));

        int Edge(int cells) => LayoutRounding.PhysicalEdge(cells * cell, scale);
    }

    internal static int AtPixel(int pixel, float cell, float scale, int limit, float scrolledIntoCell = 0)
    {
        int index = (int)Math.Clamp((pixel / (double)scale + scrolledIntoCell) / cell, 0, limit);
        while (index < limit && Edge(index + 1) <= pixel) { index++; }
        while (index > 0 && Edge(index) > pixel) { index--; }
        return index;

        int Edge(int cells) => LayoutRounding.PhysicalEdge(cells * cell - scrolledIntoCell, scale);
    }
}
