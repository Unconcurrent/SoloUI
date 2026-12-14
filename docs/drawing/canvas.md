# Drawing with Canvas

Add a `PaintBox.Paint` handler, or use the Canvas supplied to a custom `VisualPart`. Canvas draws immediately into the current surface. Keep paths and artwork as fields and prepare them before painting. The frame supplies the theme and effective font.

Try the paint surface above. Change the ink or brush width before starting the next stroke.
The input handler stores each stroke in local coordinates and calls `PaintBox.RequestRepaint()`.
The Paint handler draws the retained strokes again on each repaint. Use `Control.SurfaceToLocal`
to convert a touch gesture's surface position before appending it to a local path.

```csharp
var box = new PaintBox { Size = new(240, 100) };
box.Paint += (object _, in PaintContext p) =>
{
    p.Canvas.FillRoundedRectangle(new(8, 8, 224, 84), 8, p.Theme.Card);
    p.Canvas.DrawRoundedRectangle(new(8, 8, 224, 84), 8, p.Theme.Border);
    p.Canvas.DrawString("Hello", p.Font, new(16, 16, 208, 68),
        p.Theme.Foreground, Alignment.Center, Alignment.Center);
    return default;
};
```

Painting is synchronous. A Paint handler must return a completed ValueTask. Do not retain the Canvas or use it after the callback. Property changes, application I/O and awaited work belong in other handlers. Immediate `DrawString` can resolve a face synchronously on a cold framework lookup. Retained `Text` and visible `Rows` use the same Application font owner and can prepare layouts before drawing. A saved `DrawingPath` can be reused across paints. `Clear` retains its capacity when you rebuild it before the next paint.

Coordinates and stroke widths are logical pixels. Canvas maps them onto the current surface scale and clips them to the control and damaged region. Rectangle borders are inside their bounds. Axis-aligned borders snap to physical pixels; a zero-width stroke draws nothing. Arbitrary paths support Butt, Round and Square caps and Miter, Round and Bevel joins. Miter joins have a limit of four.

Fill rectangles, rounded rectangles, ellipses and paths with a `Color` or `LinearGradient`. Gradients interpolate premultiplied colours between their endpoints, then hold the endpoint colours outside that interval. `Color.Empty` is an error; use an explicit transparent colour when needed. Paths support lines, quadratic and cubic curves and elliptical arcs, with NonZero or EvenOdd filling.

Use `RelativeLinearGradient.Resolve(bounds)` to turn fractional endpoints into local coordinates. Pass the full shape bounds when repairing part of a surface so its gradient stays anchored.

`Clip` returns a scope. Dispose scopes in reverse order, exactly once. Painting cannot end with a clip still open.

```csharp
using (p.Canvas.Clip(new(0, 0, 100, 40)))
{
    p.Canvas.DrawPath(path, p.Theme.Foreground, 2, LineCap.Round, LineJoin.Round);
}
```

`DrawRectangleShadow` takes a `RectangleShadow`, or an offset, blur radius and colour. Declare enough paint overflow on the owning control for its shadow. The blur is evaluated directly; it does not allocate a blurred image each frame.

`DrawImage` maps a whole bitmap, or a physical source rectangle, into a logical destination. Default sampling uses bilinear enlargement and area averaging on axes reduced below half size. Choose NearestNeighbor for pixel art. Self-draws with overlap use a retained snapshot.

SoloUI.Drawing.Bitmap is a managed image and SoloUI.Drawing.Canvas is the drawing API. They use System.Drawing.Primitives for points, rectangles and colours; System.Drawing.Common is not required.

## Retain freehand drawing

Each `PaintBox` owns an optional transparent `DrawingLayer`. Start a stroke at the pointer position, append the
intermediate points and finish on release or cancellation. Use local logical coordinates. The box repaints
changed regions and composites the retained pixels over the Paint handler. Earlier strokes do not run again.

```csharp
var layer = paper.DrawingLayer;
layer.BeginStroke(new PointF(12, 16), Color.Teal, 5);
layer.LineTo(new PointF(36, 28));
layer.LineTo(new PointF(70, 10));
layer.EndStroke();
using var ink = layer.Snapshot();
ink.SavePng(output);
```

A snapshot contains the ink inside the box. It excludes the background, decorations and sibling controls.
The first stroke establishes the backing pixel density. Resizing clips or reveals pixels, and changing display
scale resamples the layer. `Clear()` removes the drawing. `Undo()` reverses the last stroke or clear while its
tiles are retained. Undo history keeps up to 32 operations, subject to a tile budget of about 32 MiB plus the
latest operation.

## Move a paint override into its owning control's composition

For a custom control, adopt a `VisualPart` in the same control that used to override `OnPaint` or
`OnPaintBackground`. Draw in `CompositionLayer.Background` for a background, `Content` for drawing beneath
child controls, or `Overlay` for drawing above them. Parts within a layer draw in adoption order. The frame uses the
owner's coordinates, theme, scale, and paint clip. The composition owns the adopted parts.

The frame calls the legacy paint overrides on controls without a visual part. Adopting the first visual part selects
composition for that control. Move both legacy overrides' drawing where needed, even if the first part is an overlay.
An explicit background part supplies the background. Without one, the frame still fills a defined `BackColor`.

For ordinary determinate or indeterminate progress, use [ProgressBar](../controls/display.md).
This example instead draws a decorative registration target. The artwork uses the size assigned in
`Arrange`, underneath any child controls. Local artwork moves with the owner during
scrolling. If it depends on an external position that SoloUI cannot observe, override
`PaintTranslatesWithOwner` to return `false`. See [scroll reuse](../controls/item-views.md).

```csharp
using System.Drawing;

internal sealed class RegistrationTarget : Control
{
    public RegistrationTarget()
    {
        Composition.Add(new TargetMark(), CompositionLayer.Content);
    }

    protected override Color DefaultBackColor(Theme theme) => theme.Card;

    private sealed class TargetMark : VisualPart
    {
        private RectangleF _bounds;

        public override SizeF Measure(SizeF available) => new(56, 56);

        public override void Arrange(RectangleF bounds) => _bounds = bounds;

        public override void Paint(in PaintContext context)
        {
            using (context.Canvas.Clip(_bounds))
            {
                var ring = RectangleF.Inflate(_bounds, -6, -6);
                if (ring.IsEmpty) return;
                context.Canvas.DrawEllipse(ring, context.Theme.Foreground);
                context.Canvas.FillEllipse(new(ring.X + ring.Width / 2 - 1,
                    ring.Y + ring.Height / 2 - 1, 2, 2), context.Theme.Foreground);
            }
        }
    }
}
```

Use `Prepare` to update retained drawing resources before paint. Keep state changes, layout invalidation and
asynchronous work outside `Paint`.

Use a visual part to add artwork to a derived `Button`. The inherited appearance supplies its background, caption and icon.
