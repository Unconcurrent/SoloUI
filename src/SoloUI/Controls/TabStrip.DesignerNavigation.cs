using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    internal TabView RevealView => _view;

    internal TabPage? ReadRevealTab(PointF point)
    {
        int index = TabAt(point);
        return (uint)index < (uint)_view.Pages.Count && !IsOverClose(index, point) ? _view.Pages[index] : null;
    }

    internal RectangleF RevealTabBounds(TabPage page)
    {
        int index = _view.Pages.IndexOf(page);
        var headers = new RectangleF(0, 0, HeadersWidth, LocalBounds.Height);
        return (uint)index < (uint)_count ? RectangleF.Intersect(TabBounds(index), headers) : RectangleF.Empty;
    }

    internal TabPage? RevealTabStep(Key key)
    {
        int count = Math.Min(_count, _view.Pages.Count);
        if (count == 0) { return null; }
        int current = Math.Max(0, _view.SelectedIndex);
        int last = count - 1;
        int index = key switch
        {
            Key.Left => Math.Max(0, current - 1),
            Key.Right => Math.Min(last, current + 1),
            Key.Home => 0,
            Key.End => last,
            _ => -1,
        };
        return (uint)index < (uint)count ? _view.Pages[index] : null;
    }
}
