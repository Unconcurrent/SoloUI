using System.Drawing;
using SoloUI.Controls.Terminal;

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
        var body = new SizeF(available.Width, available.Height - minimum);
        float height = ReferenceEquals(root, pane) ? pane.GridHeightWithStatus(body) : body.Height;
        var fit = TerminalCellFit.Within(height, pane.CellHeight, scale, 512);
        return fit.Count is 0 or 512 ? minimum : minimum + height - fit.Extent;
    }

}
