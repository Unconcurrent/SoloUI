using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI;

internal sealed class ToolTipPopup : Popup
{
    private readonly Control _content;
    private readonly bool _showsShadow;

    internal ToolTipPopup(Control owner, Control content)
    {
        HostOwner = owner;
        _content = content;
        _showsShadow = owner.Surface?.Host?.Application.PlatformIfAny?.PopupSupportsTransparency != false;
        GrabsInput = false;
        SelectionBoundary = TextSelectionBoundary.Disabled;
        Composition.Add(new BackgroundPart(_showsShadow), CompositionLayer.Background);
    }

    internal Control HostOwner { get; }

    internal override bool AcceptsInput => false;

    protected override Thickness DefaultPadding(ThemeMetrics metrics)
    {
        Thickness shell = new(metrics.FieldPadding, metrics.PopupPadding, metrics.FieldPadding, metrics.PopupPadding);
        if (!_showsShadow) { return shell; }
        var shadow = ShadowInsets(EffectiveTheme.PopoverShadow);
        return new(shell.Left + shadow.Left, shell.Top + shadow.Top, shell.Right + shadow.Right, shell.Bottom + shadow.Bottom);
    }

    protected override SizeF MeasureCore(SizeF available)
    {
        Thickness padding = Padding;
        var room = padding.Inset(available);
        SizeF size = _content.Parent == this ? _content.Measure(new(Math.Min(400, room.Width), room.Height)) : SizeF.Empty;
        return padding.Outset(new(Math.Min(400, size.Width), size.Height));
    }

    protected override void ArrangeCore(SizeF size)
    {
        if (_content.Parent != this) { return; }
        Thickness padding = Padding;
        _content.ArrangeAligned(new(new PointF(padding.Left, padding.Top), padding.Inset(size)), Alignment.Stretch, Alignment.Stretch);
    }

    private static Thickness ShadowInsets(RectangleShadow shadow) =>
        new(Math.Max(0, shadow.BlurRadius - shadow.Offset.X), Math.Max(0, shadow.BlurRadius - shadow.Offset.Y),
            Math.Max(0, shadow.BlurRadius + shadow.Offset.X), Math.Max(0, shadow.BlurRadius + shadow.Offset.Y));

    private sealed class BackgroundPart(bool showsShadow) : VisualPart
    {
        private RectangleF _bounds;

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) => _bounds = bounds;

        public override void Paint(in PaintContext context) => PrepareFrame(context.Theme).Paint(context.Canvas);

        private TooltipFrame PrepareFrame(Theme theme)
        {
            RectangleShadow? shadow = showsShadow ? theme.PopoverShadow : null;
            Thickness insets = shadow is { } effect ? ShadowInsets(effect) : default;
            RectangleF body = new(new PointF(_bounds.X + insets.Left, _bounds.Y + insets.Top), insets.Inset(_bounds.Size));
            return new(_bounds, shadow, new(body, theme.Popover), new(body, theme.Border, theme.Metrics.BorderWidth));
        }
    }

    private readonly record struct TooltipFrame(RectangleF Clear, RectangleShadow? Shadow, RectangleFill Body, OutlineStroke Border)
    {
        internal void Paint(Canvas canvas)
        {
            if (Shadow is { } shadow)
            {
                canvas.ClearRectangle(Clear);
                canvas.DrawRectangleShadow(Body.Bounds, shadow);
            }
            Body.Paint(canvas);
            Border.Paint(canvas);
        }
    }
}

internal sealed class ToolTipLabel : Label
{
    internal ToolTipLabel() { TextSelectable = false; Wrapping = TextWrapping.Wrap; }
    protected override Font? DefaultFont(Theme theme) => theme.SmallFont;
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => Thickness.Zero;
}
