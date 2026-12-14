using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Export;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    internal void CapturePdf(PdfPageCapture page, PdfGeometry geometry, ExportPageContext context)
    {
        if (!LayoutExportPage(geometry.LayoutSize, geometry.PixelsPerDip))
        {
            throw new PdfExportException(PdfExportErrorKind.Overflow, "The export root needs more room than its page layout provides.",
                context.PageNumber, _host.Root.Root.Name);
        }
        page.BeginRegion(geometry.Content, geometry.Origin);
        PaintExportPage(page, geometry.Pixels, geometry.PixelsPerDip);
        page.EndRegion();

        if (geometry.Footer.Height > 0) { CapturePdfFooter(page, geometry, context); }
    }

    internal void LayoutPdfFlow(PdfGeometry geometry)
    {
        var surface = _host.Root;
        var root = surface.Root;
        float width = geometry.LayoutSize.Width;
        long generation = FontGeneration;
        while (true)
        {
            SizeF desired = root.Measure(new SizeF(width, float.PositiveInfinity));
            if (desired.Width > width + 1 / geometry.PixelsPerDip || !float.IsFinite(desired.Height) ||
                desired.Height * (double)geometry.PixelsPerDip > int.MaxValue)
            {
                throw new PdfExportException(PdfExportErrorKind.Overflow, "The document cannot be laid out at the printable width.",
                    1, PdfFlowPlanner.Name(root));
            }
            root.ArrangeExact(new RectangleF(0, 0, width, Math.Max(desired.Height, 1 / geometry.PixelsPerDip)));
            if (generation == FontGeneration) { break; }
            generation = FontGeneration;
            root.Invalidate(Affects.Inherited);
        }
        _layoutFontGeneration = generation;
    }

    internal bool CollectPdfLineBreaks(Control control, List<int> cuts)
    {
        if (TextRenderer is not { } renderer || control.CompositionIfAny is not { } composition) { return false; }
        Visuals.Text? text = null;
        foreach (var part in composition.Parts)
        {
            if (part.Layer == CompositionLayer.Content && part.Part is Visuals.Text visual)
            {
                if (text is not null) { return false; }
                text = visual;
            }
        }
        if (text is null) { return false; }
        var origin = control.LayoutPhysicalOrigin;
        var context = new PreparationContext(control, _host.Root.EffectiveTheme, control.Font, _host.Root.Scale,
            text.ArrangedSize, isPainting: true, paintTextRenderer: renderer, paintOrigin: new PhysicalPoint(origin.X, origin.Y));
        return text.CollectPdfLineBreaks(context, cuts);
    }

    internal void CapturePdfFlowPage(PdfPageCapture page, PdfGeometry geometry, ExportPageContext context, PdfFlowPage plan)
    {
        var root = _host.Root.Root;
        var renderer = TextRenderer ?? throw page.Unsupported("The export frame has retired.");
        var canvas = new Canvas(geometry.Pixels, renderer) { ExportCapture = page };
        page.BeginRegion(geometry.Content, geometry.Origin);
        PaintPdfSlice(root, canvas, geometry, plan.Header, 0);
        PaintPdfSlice(root, canvas, geometry, plan.Body, plan.Header.Height);
        page.EndRegion();
        if (geometry.Footer.Height > 0) { CapturePdfFooter(page, geometry, context); }
        if (_layoutFontGeneration != FontGeneration)
        {
            throw new PdfExportException(PdfExportErrorKind.FontUnavailable, "The resolved fonts changed after flow layout.",
                context.PageNumber, page.ControlName);
        }
    }

    private void PaintPdfSlice(Control root, Canvas canvas, PdfGeometry geometry, PdfFlowSlice slice, int top)
    {
        if (slice.Height <= 0) { return; }
        var clip = new Rectangle(0, top, geometry.Pixels.Width, slice.Height);
        var damage = new DamageRegion(1);
        damage.Add(clip);
        if (canvas.ExportCapture is not PdfPageCapture page)
        {
            throw new InvalidOperationException("A flow slice requires a PDF capture.");
        }
        page.SetFlowSlice(clip);
        try { _ = Paint(root, canvas, geometry.PixelsPerDip, damage, new Point(0, top - slice.Top), clip); }
        finally { page.SetFlowSlice(null); }
    }

    private void CapturePdfFooter(PdfPageCapture page, PdfGeometry geometry, ExportPageContext context)
    {
        var theme = _host.Root.EffectiveTheme;
        float scale = .75f / geometry.PointsPerPixel;
        Size size = new((int)Math.Ceiling(geometry.Footer.Width / geometry.PointsPerPixel),
            (int)Math.Ceiling(geometry.Footer.Height / geometry.PointsPerPixel));
        var renderer = new Text.TextRenderer(_host.Application.TextLayouts, scale, theme);
        var canvas = new Canvas(size, renderer) { ExportCapture = page };
        var bounds = new RectangleF(0, 0, geometry.Footer.Width / .75f, geometry.Footer.Height / .75f);
        page.EnterControl(_host.Root.Root);
        page.BeginRegion(geometry.Footer, geometry.Footer.Location);
        canvas.BeginPaint(Point.Empty, scale, new[] { new Rectangle(Point.Empty, size) });
        try
        {
            string number = FormattableString.Invariant($"Page {context.PageNumber} of {context.PageCount}");
            canvas.DrawString(number, theme.Font, bounds, theme.Foreground, Alignment.End, Alignment.Center);
            canvas.EndPaint();
        }
        finally { canvas.AbortPaint(); }
        page.EndRegion();
    }
}
