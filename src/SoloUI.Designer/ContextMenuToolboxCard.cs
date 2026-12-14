using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Designer;

internal static class ContextMenuToolboxCard
{
    private const string _title = "Context menu";
    private const string _empty = "No items";

    internal static SizeF Measure(TextRenderer? renderer, Theme theme, string? titleText = null, string? emptyText = null)
    {
        if (renderer is null) { return new(150, 44); }
        var available = new SizeF(float.PositiveInfinity, float.PositiveInfinity);
        var title = renderer.Measure(titleText ?? _title, theme.SectionHeaderFont, available, TextWrapping.NoWrap);
        var empty = renderer.Measure(emptyText ?? _empty, theme.Font, available, TextWrapping.NoWrap);
        return new(Math.Max(150, Math.Max(title.Width, empty.Width) + (2 * ToolboxCardPrimitives.Padding)),
            Math.Max(44, title.Height + empty.Height + (2 * ToolboxCardPrimitives.Padding)));
    }

    internal static void Paint(Canvas canvas, RectangleF bounds, Theme theme, string? title, string? emptyText) =>
        ToolboxCardPrimitives.Paint(canvas, bounds, theme, title ?? _title, emptyText ?? _empty);

    internal static ToolboxPopupCue PreparePopupCue(RectangleF card, RectangleF connector, Rectangle clip, string? title,
        string? emptyText) => new(card, connector, clip, title ?? _title, emptyText ?? _empty);

    internal sealed class Specimen : Control
    {
        private readonly string? _titleText;
        private readonly string? _emptyText;

        internal Specimen(string? title = null, string? emptyText = null)
        {
            _titleText = title;
            _emptyText = emptyText;
            Composition.Add(new CardPart(this), CompositionLayer.Content);
        }

        protected override SizeF MeasureCore(SizeF available) =>
            ContextMenuToolboxCard.Measure(Surface?.TextRenderer, EffectiveTheme, _titleText, _emptyText);

        private sealed class CardPart(Specimen owner) : VisualPart
        {
            public override SizeF Measure(SizeF available) => SizeF.Empty;

            public override void Arrange(RectangleF bounds) { }

            public override void Paint(in PaintContext context) =>
                ContextMenuToolboxCard.Paint(context.Canvas, owner.LocalBounds, context.Theme, owner._titleText, owner._emptyText);
        }
    }
}

internal readonly record struct ContextMenuToolboxCue(
    Rectangle Card, Rectangle Connector, Rectangle Clip, float Scale, string? Title = null, string? EmptyText = null)
{
    internal Rectangle Damage => Rectangle.Union(Card, Connector);

    internal RectangleF LogicalCard => Logical(Card);

    internal void Paint(in PaintContext context)
    {
        context.Canvas.FillRectangle(Logical(Connector), context.Theme.Border);
        ContextMenuToolboxCard.Paint(context.Canvas, LogicalCard, context.Theme, Title, EmptyText);
    }

    internal ToolboxPopupCue ForPopup() => ContextMenuToolboxCard.PreparePopupCue(LogicalCard, Logical(Connector), Clip, Title, EmptyText);

    private RectangleF Logical(Rectangle rectangle) =>
        new(LayoutRounding.LogicalEdge(rectangle.X, Scale), LayoutRounding.LogicalEdge(rectangle.Y, Scale),
            LayoutRounding.LogicalEdge(rectangle.Width, Scale), LayoutRounding.LogicalEdge(rectangle.Height, Scale));

    internal static ContextMenuToolboxCue? Fit(Rectangle owner, Rectangle canvas, SizeF size, float scale)
    {
        owner = Rectangle.Intersect(owner, canvas);
        int width = LayoutRounding.PhysicalEdge(LayoutRounding.CeilingSize(size.Width, scale), scale);
        int height = LayoutRounding.PhysicalEdge(LayoutRounding.CeilingSize(size.Height, scale), scale);
        if (owner.Width <= 0 || owner.Height <= 0 || width > canvas.Width || height > canvas.Height) { return null; }
        int gap = Math.Max(1, LayoutRounding.PhysicalEdge(8, scale));
        int x = Math.Clamp(owner.X, canvas.Left, canvas.Right - width);
        int y = Math.Clamp(owner.Y, canvas.Top, canvas.Bottom - height);
        int middleX = Math.Clamp(owner.Left + (owner.Width / 2), x, x + width - 1);
        int middleY = Math.Clamp(owner.Top + (owner.Height / 2), y, y + height - 1);
        if (canvas.Right - owner.Right >= gap + width)
        {
            return new(new(owner.Right + gap, y, width, height), new(owner.Right, middleY, gap, 1), canvas, scale);
        }
        if (owner.Left - canvas.Left >= gap + width)
        {
            return new(new(owner.Left - gap - width, y, width, height), new(owner.Left - gap, middleY, gap, 1), canvas, scale);
        }
        if (canvas.Bottom - owner.Bottom >= gap + height)
        {
            return new(new(x, owner.Bottom + gap, width, height), new(middleX, owner.Bottom, 1, gap), canvas, scale);
        }
        return owner.Top - canvas.Top >= gap + height
            ? new(new(x, owner.Top - gap - height, width, height), new(middleX, owner.Top - gap, 1, gap), canvas, scale)
            : null;
    }
}
