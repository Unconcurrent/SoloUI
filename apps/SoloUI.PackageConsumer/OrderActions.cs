using System.Drawing;

namespace PackageConsumer;

/// <summary>The order editor's actions wrap without changing control identity or navigation state.</summary>
internal sealed class OrderActions : Panel
{
    private const float _gap = 8;

    protected override SizeF MeasureCore(SizeF available)
    {
        float width = FitToPixels(available.Width);
        var offer = new SizeF(width, available.Height);
        foreach (var control in Controls) { control.Measure(offer); }
        return Place(width, arrange: false);
    }

    protected override void ArrangeCore(SizeF size) => Place(FitToPixels(size.Width), arrange: true);

    private SizeF Place(float width, bool arrange)
    {
        float x = 0, y = 0, rowHeight = 0, used = 0;
        foreach (var control in Controls)
        {
            if (!control.Visible) { continue; }
            var desired = control.DesiredSize;
            if (x > 0 && x + desired.Width > width)
            { x = 0; y += rowHeight + _gap; rowHeight = 0; }
            if (arrange) { control.Arrange(new(x, y, MathF.Min(width, desired.Width), desired.Height)); }
            x += desired.Width + _gap;
            used = MathF.Max(used, x - _gap);
            rowHeight = MathF.Max(rowHeight, desired.Height);
        }
        return new(MathF.Min(width, used), y + rowHeight);
    }
}
