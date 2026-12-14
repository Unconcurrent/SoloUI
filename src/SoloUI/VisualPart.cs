using System.Drawing;

namespace SoloUI;

/// <summary>A visual part rendered by its owning control's composition.</summary>
public abstract class VisualPart : ControlPart
{
    /// <summary>Creates a visual whose painting is conservatively repainted when scrolled.</summary>
    protected VisualPart() { }

    /// <summary>Creates a visual whose pixels can move with its owner by a whole physical pixel displacement.</summary>
    /// <param name="translationInvariantType">The concrete visual type making the guarantee, supplied as typeof of that type.</param>
    /// <remarks>
    /// With unchanged content, style and size, preparation, arrangement and painting must produce the same local pixels
    /// after the move. Do not declare this for drawing that depends on a window coordinate or damage location.
    /// A derived visual does not inherit the declaration.
    /// </remarks>
    protected VisualPart(Type translationInvariantType)
    {
        ArgumentNullException.ThrowIfNull(translationInvariantType);
        PaintTranslatesWithOwner = GetType() == translationInvariantType;
    }

    internal RectangleF? PaintBounds { get; private set; }

    /// <summary>Declares a control-local rectangle whose snapped physical bounds contain all of this part's paint.</summary>
    /// <remarks>Include strokes, shadows and antialiasing. A part that cannot bound its paint should omit this declaration.</remarks>
    protected void SetPaintBounds(RectangleF bounds)
    {
        Drawing.PixelGeometry.Validate(bounds);
        Owner?.VerifyPartOwnerAccess();
        if (PaintBounds == bounds) { return; }
        bool register = PaintBounds is null;
        PaintBounds = bounds;
        if (register) { Owner?.Surface?.TrackVisual(this); }
        InvalidateVisual();
    }

    /// <summary>Schedules repaint of this part after its appearance changes without changing its layout.</summary>
    protected void InvalidateVisual()
    {
        if (Owner is not { } owner) { return; }
        owner.VerifyPartOwnerAccess();
        if (PaintBounds is null) { owner.Invalidate(Affects.Paint); }
        else { owner.Surface?.InvalidateVisual(this); }
    }

    internal SizeF ArrangedSize { get; set; }

    internal bool PaintTranslatesWithOwner { get; }
    internal virtual bool UsesCustomRasterPaint => GetType().Assembly != typeof(VisualPart).Assembly;

    /// <summary>Prepares resources for the current style, scale and available size.</summary>
    /// <param name="context">The current preparation inputs.</param>
    public virtual void Prepare(PreparationContext context)
    {
    }

    /// <summary>Measures the part in logical units.</summary>
    /// <param name="available">The available size.</param>
    /// <returns>The requested size.</returns>
    public abstract SizeF Measure(SizeF available);

    /// <summary>Assigns bounds in the owning control's local coordinates.</summary>
    /// <param name="bounds">The assigned bounds.</param>
    public abstract void Arrange(RectangleF bounds);

    /// <summary>Draws into the owner's current frame.</summary>
    /// <param name="context">The frame context, valid only during this call.</param>
    public abstract void Paint(in PaintContext context);
}

/// <summary>The resolved style and geometry inputs for synchronous visual preparation.</summary>
public readonly ref struct PreparationContext
{
    private readonly Text.TextRenderer? _paintTextRenderer;

    internal PreparationContext(Control owner, Theme theme, Text.Font font, float scale, SizeF available, bool isPainting,
        Text.TextRenderer? paintTextRenderer = null, Drawing.PhysicalPoint paintOrigin = default, RectangleF paintDamage = default)
    {
        Owner = owner;
        Theme = theme;
        Font = font;
        Scale = scale;
        Available = available;
        IsPainting = isPainting;
        _paintTextRenderer = paintTextRenderer;
        PaintOrigin = paintOrigin;
        PaintDamage = paintDamage;
    }

    /// <summary>Gets the control that owns the prepared part.</summary>
    public Control Owner { get; }

    /// <summary>Gets the owner's effective theme.</summary>
    public Theme Theme { get; }

    /// <summary>Gets the owner's effective font.</summary>
    public Text.Font Font { get; }

    /// <summary>Gets the physical pixels per logical unit.</summary>
    public float Scale { get; }

    /// <summary>Gets the available size in logical units.</summary>
    public SizeF Available { get; }

    /// <summary>Gets whether this preparation immediately precedes painting.</summary>
    public bool IsPainting { get; }

    internal Text.TextRenderer? TextRenderer => IsPainting ? _paintTextRenderer : Owner.Surface?.TextRenderer;

    internal Drawing.PhysicalPoint PaintOrigin { get; }

    internal RectangleF PaintDamage { get; }
}
