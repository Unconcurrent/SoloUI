using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI;

public abstract partial class Control
{
    /// <summary>Gets a capability supplied by this control or one of its adopted parts.</summary>
    /// <typeparam name="T">The capability interface.</typeparam>
    /// <returns>The live provider, or null when the control does not offer the capability.</returns>
    public T? GetCapability<T>() where T : class
    {
        VerifyMutable();
        var provider = this as T;
        if (_composition is not { } composition)
        {
            return provider;
        }

        foreach (var entry in composition.Parts)
        {
            if (entry.Part is T candidate)
            {
                if (provider is not null)
                {
                    throw new InvalidOperationException("The control has more than one provider for this capability.");
                }

                provider = candidate;
            }
        }

        return provider;
    }

    internal SizeF MeasureComposition(SizeF available)
    {
        var padding = Padding;
        var inner = padding.Inset(available);
        var result = SizeF.Empty;
        if (_composition is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Layer != CompositionLayer.Content || entry.Part is not VisualPart visual)
                {
                    continue;
                }

                visual.Prepare(CreateMeasurementContext(inner));
                var desired = visual.Measure(inner);
                result.Width = MathF.Max(result.Width, desired.Width);
                result.Height = MathF.Max(result.Height, desired.Height);
            }
        }

        return padding.Outset(result);
    }

    private protected virtual void ArrangeComposition(SizeF size)
    {
        if (_composition is not { } composition)
        {
            return;
        }

        var padding = Padding;
        var bounds = new RectangleF(PointF.Empty, size);
        var content = new RectangleF(padding.Left, padding.Top,
            MathF.Max(0, size.Width - padding.Horizontal), MathF.Max(0, size.Height - padding.Vertical));
        foreach (var entry in composition.Parts)
        {
            if (entry.Part is VisualPart visual)
            {
                var assigned = entry.Layer == CompositionLayer.Content ? content : bounds;
                visual.ArrangedSize = assigned.Size;
                visual.Arrange(assigned);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void PaintCompositionLayer(CompositionLayer layer, in PaintContext context)
    {
        if (_composition is not { } composition || !composition.HasVisualLayer(layer))
        {
            return;
        }

        foreach (var entry in composition.Parts)
        {
            if (entry.Layer == layer && entry.Part is VisualPart visual &&
                (visual.PaintBounds is not { } bounds || context.Canvas.IntersectsPaint(bounds)))
            {
                visual.Prepare(new(this, context.Theme, context.Font, context.Canvas.Scale, visual.ArrangedSize,
                    isPainting: true, paintTextRenderer: context.Canvas.Text, paintOrigin: context.Canvas.PhysicalOrigin,
                    paintDamage: context.Damage));
                if (context.Canvas.ExportCapture is { } capture && visual.UsesCustomRasterPaint)
                {
                    capture.PaintRaster(this, context, visual);
                }
                else if (context.Canvas.PdfObservation is { } observation && visual.UsesCustomRasterPaint)
                {
                    observation.ObserveRaster(this, context, visual);
                }
                else { visual.Paint(context); }
            }
        }
    }

    private void TrackCompositionVisuals(SurfaceRoot surface, bool attach)
    {
        if (_composition is not { } composition) { return; }
        foreach (var entry in composition.Parts)
        {
            if (entry.Part is not VisualPart { PaintBounds: not null } part) { continue; }
            if (attach) { surface.TrackVisual(part); }
            else { surface.UntrackVisual(part); }
        }
    }

    private PreparationContext CreateMeasurementContext(SizeF available)
    {
        return new PreparationContext(this, EffectiveTheme, Font, _surface?.Scale ?? 1f, available, isPainting: false);
    }
}
