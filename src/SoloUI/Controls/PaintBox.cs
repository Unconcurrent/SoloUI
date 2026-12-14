// Design: PaintBox.
// Look: Nothing of its own: the Paint handler draws with the frame's Canvas and the window's theme.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.

using System.Drawing;

namespace SoloUI.Controls;

/// <summary>A custom immediate drawing surface with a synchronous Paint event.</summary>
public class PaintBox : Control
{
    private DelegateList<UIPaintHandler> _paint;
    private Drawing.DrawingSurface? _drawing;

    /// <summary>Gets this box's retained drawing layer, painted after the background and Paint handlers.</summary>
    public Drawing.DrawingSurface DrawingLayer
    {
        get
        {
            VerifyPartOwnerAccess();
            return _drawing ??= new(this);
        }
    }

    /// <summary>Gets the immutable table describing the synchronous Paint event.</summary>
    public static new DesignTable<PaintBox> DesignInfo { get; } =
        DesignTable.Extend<PaintBox>(Control.DesignInfo, static () => new PaintBox())
            .PaintEvent(nameof(Paint), static (box, handler) => box.Paint += handler,
                static (box, handler) => box.Paint -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty surface with automatic size and no background role.</summary>
    public PaintBox()
    {
        RegisterOwnedEvent(() => { _paint = default; _drawing?.Release(); });
        Composition.Add(new PaintPart(this), CompositionLayer.Content);
    }

    /// <summary>Draws with the frame's borrowed context; each handler must complete synchronously.</summary>
    public event UIPaintHandler Paint
    {
        add
        {
            VerifyPartOwnerAccess();
            bool existed = HasPaintHandlers;
            _paint.Add(value);
            if (!existed && HasPaintHandlers) { Invalidate(Affects.Paint); }
        }
        remove
        {
            VerifyOwnerThread();
            bool existed = HasPaintHandlers;
            _paint.Remove(value);
            if (existed && !HasPaintHandlers && !IsDisposingOrDisposed) { Invalidate(Affects.Paint); }
        }
    }

    /// <summary>Requests repaint after the application changes data read by the Paint handler.</summary>
    public void RequestRepaint()
    {
        VerifyMutable();
        Invalidate(Affects.Paint);
    }

    /// <summary>Requests repaint of a rectangle in local coordinates, including its fractional edge pixels.</summary>
    public void RequestRepaint(RectangleF area)
    {
        VerifyMutable();
        Drawing.PixelGeometry.Validate(area);
        InvalidateRegion(area);
    }

    internal bool HasStockMovePaint =>
        GetType() == typeof(PaintBox) && CompositionIfAny?.Parts is [{ Layer: CompositionLayer.Content, Part: PaintPart }];

    private bool HasPaintHandlers => _paint.Items is { Length: > 0 };

    internal bool CanProjectEmptyPaintBox => HasStockMovePaint && !HasPaintHandlers && _drawing is not { IsEmpty: false };

    private sealed class PaintPart(PaintBox box) : VisualPart, Visuals.IProjectedLeafVisual
    {
        internal override bool UsesCustomRasterPaint => true;
        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }
        // Only the empty stock shape uses composed projection. Registered paint is replayed by the frame.
        public void PaintProjected(in PaintContext context, in RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            box.VerifyPartOwnerAccess();
            var handlers = box._paint.Items;
            for (int index = 0; handlers is not null && index < handlers.Length && box.CanDeliverOwnedEvent; index++)
            {
                SynchronousEvent.Consume(handlers[index](box, in context));
            }
            box._drawing?.Paint(context.Canvas);
        }
    }
}
