using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private HeaderPaint PrepareHeader(Theme theme, RectangleF tab, TabPage? page, bool selected, bool hovered)
    {
        var metrics = theme.Metrics;
        var line = Math.Min(tab.Height, metrics.BorderWidth);
        var face = PrepareHeaderFace(theme, tab, selected, hovered, line);
        var stripes = PrepareHeaderStripes(theme, tab, page, selected, line);

        var edge = _view.UseMacCaptionTabs || _view.HeaderAppearance is not null
            ? default(Visuals.RectangleFill)
            : new(new(tab.Right - line, tab.Y, line, tab.Height - line),
                _view.BreezeCaptionColors is { } colors ? Color.FromArgb(32, colors.Foreground) : theme.Border);
        var color = HeaderInk(theme, selected);
        var close = page?.CanClose == true ? CloseBounds(tab) : RectangleF.Empty;
        float textStart = HeaderContentStart(tab, close);
        Visuals.ArtworkMark artwork = default;
        if (page?.Icon is { } icon)
        {
            float right = !_view.UseMacCaptionTabs && page.CanClose ? close.Left : tab.Right;
            float extent = Math.Min(metrics.SmallIconSize, Math.Min(tab.Height, right - textStart));
            if (extent > 0) { artwork = new(icon, new(textStart, tab.Y + (tab.Height - extent) / 2, extent, extent), color); }
        }

        var (closeFace, closeArtwork, closeGlow) = PrepareClose(theme, page, close, color, selected, hovered);
        var progress = PrepareHeaderProgress(theme, tab, page?.HeaderProgress, selected, line);
        return new(face, stripes, edge, artwork, closeFace, closeArtwork, closeGlow, progress,
            TabCaptionBounds(tab, close, page?.Icon), color, _view.UseMacCaptionTabs ? metrics.CornerRadius : 0);
    }

    private Visuals.RectangleFills PrepareHeaderStripes(Theme theme, RectangleF tab, TabPage? page, bool selected, float line)
    {
        float warningHeight = Math.Min(tab.Height - line, 2);
        var selectionColor = _view.HeaderAppearance?.SelectionLineColor ?? Color.Empty;
        var blue = selected && _view.ShowSelectionStripe
            ? new Visuals.RectangleFill(SelectionStripeBounds(tab, line),
                selectionColor.IsEmpty ? theme.Primary : selectionColor) : default;
        var gold = page?.HeaderWarning == true && warningHeight > 0
            ? new Visuals.RectangleFill(WarningStripeBounds(tab, tab.Y + line, warningHeight),
                WarningStripeColor(theme.Warning, page.HeaderWarningDimmed)) : default;
        return new(blue, gold);
    }

    private RectangleF SelectionStripeBounds(RectangleF tab, float line)
    {
        if (_view.HeaderAppearance is { } appearance)
        {
            var bounds = StyledFaceBounds(tab, appearance);
            var height = Math.Min(bounds.Height, appearance.SelectionLineHeight);
            return new(bounds.Left, appearance.SelectionLineAtBottom ? bounds.Bottom - height : bounds.Top,
                bounds.Width, height);
        }
        if (!_view.UseMacCaptionTabs) { return new(tab.X, tab.Y, tab.Width, line); }
        return CenteredCaptionMarker(tab, tab.Bottom - 5 - line, line);
    }

    private static Color WarningStripeColor(Color warning, bool dimmed) => dimmed
        ? Color.FromArgb(warning.A, warning.R * 3 / 5, warning.G * 3 / 5, warning.B * 3 / 5) : warning;

    private RectangleF WarningStripeBounds(RectangleF tab, float y, float height)
    {
        if (_view.HeaderAppearance is { } appearance)
        {
            var bounds = StyledFaceBounds(tab, appearance);
            float left = Math.Min(bounds.Right, Math.Max(bounds.Left, tab.Left + HeaderInset(tab.Width)));
            float selectionHeight = Math.Min(bounds.Height, appearance.SelectionLineHeight);
            float top = appearance.SelectionLineAtBottom ? bounds.Top : bounds.Top + selectionHeight;
            return new(left, top, Math.Min(bounds.Right - left, appearance.RunningIndicatorWidth),
                Math.Min(bounds.Height - selectionHeight, height));
        }
        return _view.UseMacCaptionTabs ? CenteredCaptionMarker(tab, y, height) : new(tab.X, y, tab.Width, height);
    }

    private Visuals.RectangleFill PrepareHeaderProgress(Theme theme, RectangleF tab, float? progress, bool selected, float line)
    {
        if (progress is not { } fraction || tab.Width <= line) { return default; }
        if (_view.HeaderAppearance is { } appearance)
        {
            var bounds = StyledFaceBounds(tab, appearance);
            if (selected && appearance.SelectionLineAtBottom)
            {
                bounds.Height -= Math.Min(bounds.Height, appearance.SelectionLineHeight);
            }
            float mark = Math.Min(2, bounds.Height);
            return new(new(bounds.X, bounds.Bottom - mark, bounds.Width * fraction, mark), theme.Primary);
        }
        float height = Math.Min(2, tab.Height);
        return new(new(tab.X, tab.Bottom - height, (tab.Width - line) * fraction, height), theme.Primary);
    }

    private static RectangleF CenteredCaptionMarker(RectangleF tab, float y, float height)
    {
        float width = Math.Min(18, tab.Width / 2);
        return new(tab.X + (tab.Width - width) / 2, y, width, height);
    }

    private HeaderFace PrepareHeaderFace(Theme theme, RectangleF tab,
        bool selected, bool hovered, float line)
    {
        if (_view.HeaderAppearance is { } appearance)
        {
            var visibleFace = StyledFaceBounds(tab, appearance);
            var gradient = (selected ? appearance.Selected : hovered ? appearance.Hovered : appearance.Inactive)
                .Resolve(visibleFace);
            float radius = Math.Min(appearance.CornerRadius, Math.Min(visibleFace.Width / 2, visibleFace.Height));
            var shape = visibleFace;
            // Continue below the header clip so its bottom joins the content with square corners.
            shape.Height += radius;
            return new(new(shape, gradient.EndColor), radius, appearance.Outline, line, gradient, visibleFace);
        }
        if (_view.UseMacCaptionTabs)
        {
            if (!selected && !hovered) { return default; }
            var bounds = new RectangleF(tab.X + 2, tab.Y + 2, Math.Max(0, tab.Width - 4), Math.Max(0, tab.Height - 4));
            float radius = bounds.Height / 2;
            if (selected)
            {
                var border = Color.FromArgb(68, theme.SecondaryForeground);
                return new(new(bounds, theme.Secondary), radius, border, line);
            }
            return new(new(bounds, Color.FromArgb(18, theme.CardForeground)), radius);
        }

        if (selected) { return new(new(tab, theme.Background)); }
        if (!hovered) { return default; }
        var hoverBounds = new RectangleF(tab.X, tab.Y, tab.Width, tab.Height - line);
        return new(new(hoverBounds, CaptionHover(theme, VisualState.Hovered)));
    }

    private static RectangleF StyledFaceBounds(RectangleF tab, TabHeaderAppearance appearance)
    {
        float inset = Math.Min(tab.Width / 2, appearance.SideInset);
        float top = Math.Min(tab.Height, appearance.TopInset);
        return new(tab.X + inset, tab.Y + top, tab.Width - 2 * inset, tab.Height - top);
    }

    private readonly record struct HeaderFace(Visuals.RectangleFill Fill, float Radius = 0,
        Color Border = default, float BorderWidth = 0, LinearGradient? Gradient = null, RectangleF Clip = default);

    private readonly record struct HeaderPaint(HeaderFace Face, Visuals.RectangleFills Stripes,
        Visuals.RectangleFill Edge, Visuals.ArtworkMark Artwork,
        Visuals.RectangleFill CloseFace, Visuals.ArtworkMark CloseArtwork, bool CloseGlow, Visuals.RectangleFill Progress,
        RectangleF Caption, Color CaptionInk, float CloseRadius)
    {
        internal void PaintFace(Canvas canvas)
        {
            if (Face.Gradient is { } gradient)
            {
                if (Face.Clip.Width > 0 && Face.Clip.Height > 0)
                {
                    using var clip = canvas.Clip(Face.Clip);
                    if (canvas.ExportTarget is null) { canvas.FillRoundedRectangle(Face.Fill.Bounds, Face.Radius, gradient); }
                    else { PaintFill(canvas, Face.Fill, Face.Radius); }
                    PaintHeaderBorder(canvas, Face);
                }
            }
            else
            {
                PaintFill(canvas, Face.Fill, Face.Radius);
                PaintHeaderBorder(canvas, Face);
            }
            Stripes.Paint(canvas);
            Edge.Paint(canvas);
            Artwork.Paint(canvas);
            PaintFill(canvas, CloseFace, CloseRadius);
            CloseArtwork.Paint(canvas, CloseGlow);
            Progress.Paint(canvas);
        }

        private static void PaintFill(Canvas canvas, Visuals.RectangleFill fill, float radius)
        {
            if (fill.Ink.IsEmpty) { return; }
            if (radius > 0) { canvas.FillRoundedRectangle(fill.Bounds, radius, fill.Ink); }
            else { fill.Paint(canvas); }
        }
    }
}
