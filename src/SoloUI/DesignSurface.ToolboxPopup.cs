using System.Drawing;
using SoloUI.Controls;
using SoloUI.Visuals;

namespace SoloUI;

public sealed partial class DesignSurface
{
    internal ToolboxPopupPaint? ToolboxPopupPaint { get; private set; }
    internal Action<WindowHost>? PopupLayoutSettled { get; set; }

    internal void PresentToolboxPopup(ToolboxPopupPaint? paint)
    {
        if (ToolboxPopupPaint == paint) { return; }
        Damage(ToolboxPopupPaint);
        ToolboxPopupPaint = paint;
        Damage(paint);

        static void Damage(ToolboxPopupPaint? candidate)
        {
            if (candidate is not { } placement || placement.Host.Root.Host != placement.Host) { return; }
            placement.Host.Root.AddDamage(placement.Bounds);
            placement.Host.Root.RequestFrame();
        }
    }
}

internal readonly record struct ToolboxPopupPaint(WindowHost Host, Rectangle Bounds, ulong Revision,
    ToolboxPopupRow? Row, ToolboxPopupCue? Cue)
{
    internal void Paint(in PaintContext context)
    {
        if (Row is { } row) { row.Paint(context); }
        else if (Cue is { } cue) { cue.Paint(context); }
    }
}

internal readonly record struct ToolboxPopupRow(Menu Menu, MenuItem Specimen, RectangleF Bounds, Rectangle Clip)
{
    internal void Paint(in PaintContext context)
    {
        using var clip = context.Canvas.ClipPhysical(Clip);
        Specimen.PaintToolboxMenuRow(context, Menu, Bounds);
    }
}

internal readonly record struct ToolboxPopupCue(RectangleF Card, RectangleF Connector, Rectangle Clip, string Title, string EmptyText)
{
    internal void Paint(in PaintContext context)
    {
        using var clip = context.Canvas.ClipPhysical(Clip);
        context.Canvas.FillRectangle(Connector, context.Theme.Border);
        ToolboxCardPrimitives.Paint(context.Canvas, Card, context.Theme, Title, EmptyText);
    }
}
