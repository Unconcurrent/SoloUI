using System.Drawing;

namespace SoloUI.Controls;

internal interface ITabHeaderDocking
{
    void Begin(TabPage source, TabPage? previous);
    void Preview(PointF position, TabPage? underHeader, bool inStrip);
    void End(PointF? drop);
}

public partial class TabView
{
    internal ITabHeaderDocking? HeaderDocking { get; set; }
    internal bool TryHeaderInsertion(PointF point, out int index, out RectangleF marker, out RectangleF target)
    {
        if (_strip.TryInsertion(point, out index, out marker))
        {
            target = new RectangleF(_strip.WindowOrigin, _strip.LocalBounds.Size);
            return true;
        }
        target = RectangleF.Empty;
        if (CaptionHeader is not ICaptionDragContent caption) return false;
        var blank = caption.BlankCaptionBounds;
        blank.Offset(CaptionHeader.WindowOrigin);
        if (!blank.Contains(point) || !_strip.TryAppendInsertion(out index, out marker)) return false;
        target = blank;
        return true;
    }
}
