using System.Drawing;
using SoloUI.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Visuals;

/// <summary>Displays borrowed bitmap artwork using the surface's shared sampler.</summary>
public sealed class ImagePart() : VisualPart(typeof(ImagePart)), IProjectedLeafVisual
{
    private Bitmap? _source;
    private ImageSizing _sizing;
    private RectangleF _bounds;
    private float _zoom = 1;
    private PointF _translation;

    /// <summary>Gets or sets borrowed artwork. Its creator retains ownership and keeps it alive for each consumer.</summary>
    public Bitmap? Source
    {
        get => _source;
        set => SetSource(value);
    }

    /// <summary>Gets or sets the arrangement of the source pixels in the assigned bounds.</summary>
    public ImageSizing Sizing
    {
        get => _sizing;
        set
        {
            VerifyAccess();
            if (value is < ImageSizing.Fit or > ImageSizing.Original) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_sizing == value) { return; }
            _sizing = value;
            Owner?.Invalidate(Affects.Paint);
        }
    }

    /// <inheritdoc/>
    public override SizeF Measure(SizeF available) => _source is { } source ? new(source.Width, source.Height) : SizeF.Empty;

    /// <inheritdoc/>
    public override void Arrange(RectangleF bounds) => _bounds = bounds;

    /// <inheritdoc/>
    public override void Paint(in PaintContext context) => PaintIn(in context, in _bounds);

    void IProjectedLeafVisual.PaintProjected(in PaintContext context, in RectangleF bounds) => PaintIn(in context, in bounds);

    private void PaintIn(in PaintContext context, in RectangleF bounds)
    {
        if (_source is not { } source) { return; }
        var amount = context.State == VisualState.Disabled ? context.Theme.DisabledAmount : 0;
        if (_zoom == 1 && _translation == PointF.Empty)
        {
            context.Canvas.DrawCachedImage(source, bounds, _sizing, context.Theme.Background, amount);
            return;
        }
        var size = _sizing == ImageSizing.Original ? new SizeF(source.Width, source.Height) : bounds.Size;
        var transformed = new RectangleF(bounds.X + _translation.X, bounds.Y + _translation.Y,
            size.Width * _zoom, size.Height * _zoom);
        using var clip = context.Canvas.Clip(bounds);
        context.Canvas.DrawCachedImage(source, transformed,
            _sizing == ImageSizing.Original ? ImageSizing.Stretch : _sizing, context.Theme.Background, amount);
    }

    internal void SetViewport(float zoom, PointF translation)
    {
        if (_zoom == zoom && _translation == translation) { return; }
        _zoom = zoom;
        _translation = translation;
        Owner?.Invalidate(Affects.Paint);
    }

    internal bool SetSource(Bitmap? source)
    {
        VerifyAccess();
        source?.VerifyAlive();
        if (ReferenceEquals(_source, source)) { return false; }
        _source = source;
        Owner?.Invalidate(Affects.Measure | Affects.Paint);
        return true;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { _source = null; }
        base.Dispose(disposing);
    }

    private void VerifyAccess()
    {
        if (Owner is { } owner) { owner.VerifyPartOwnerAccess(); }
        else { VerifyAvailable(); }
    }
}
