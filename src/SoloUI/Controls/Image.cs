// Design: Image.
// Look: The bitmap only, no border or fill. Fit keeps the aspect ratio inside the bounds and centres it, Fill keeps
//   the ratio and crops to cover, Stretch ignores the ratio, Original shows it at its logical size, start aligned and
//   clipped. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Render: Scale with the shared premultiplied resampler; cache the scaled image per size and scale so repaints only
//   copy. Disabled draws the image at the disabled mix toward Background.

using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;
using System.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Controls;

/// <summary>Displays bitmap artwork using shared sizing and sampling.</summary>
public partial class Image : Control
{
    private readonly ValueChangeEvent<EventArgs> _sourceChanged;
    private readonly ImagePart _artwork = new();
    private bool _panAndZoom;
    private float _zoom = 1;
    private float _gestureZoom = 1;
    private PointF _translation;
    private PointF _zoomAnchor;

    /// <summary>Gets the design table, which preserves Source as a reference to its creator's asset.</summary>
    public static new DesignTable<Image> DesignInfo { get; } = DesignTable.Extend<Image>(Control.DesignInfo, static () => new Image())
        .Reference(nameof(Source), static image => image.Source, static (image, value) => image.Source = value)
        .Value(nameof(Sizing), static image => image.Sizing, static (image, value) => image.Sizing = value,
            static (Image image, out ImageSizing value) => (value = image.Sizing) != ImageSizing.Fit,
            static image => image.Sizing = ImageSizing.Fit, static (_, value) => $"global::SoloUI.Drawing.ImageSizing.{value}")
        .Value(nameof(PanAndZoom), static image => image.PanAndZoom, static (image, value) => image.PanAndZoom = value,
            static (Image image, out bool value) => value = image.PanAndZoom, static image => image.PanAndZoom = false,
            CodeWriters.Boolean)
        .Event<EventArgs>(nameof(SourceChanged), static (image, handler) => image.SourceChanged += handler,
            static (image, handler) => image.SourceChanged -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    internal static DesignMember SourceDesignMember { get; } =
        DesignInfo.Members.Single(static member => member.Name == nameof(Source));

    /// <summary>Creates an empty image with automatic size, no border and Fit sizing.</summary>
    public Image()
    {
        _sourceChanged = new(this, DeliverSourceChanged);
        Composition.Add(_artwork, CompositionLayer.Content);
    }

    /// <summary>Occurs after the primary bitmap content changes.</summary>
    public event UIHandler<EventArgs> SourceChanged
    {
        add => _sourceChanged.Add(value);
        remove => _sourceChanged.Remove(value);
    }

    /// <summary>Gets or sets the borrowed source bitmap. The caller keeps it alive and owns its disposal.</summary>
    public Bitmap? Source
    {
        get => _artwork.Source;
        set
        {
            if (_artwork.SetSource(value))
            {
                SetImageViewport(1, default);
                NotifyDesignPresentationChanged();
                _sourceChanged.Raise(EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets or sets fitting, cropping, stretching or original-size placement; Fit by default.</summary>
    public ImageSizing Sizing
    {
        get => _artwork.Sizing;
        set
        {
            var previous = _artwork.Sizing;
            _artwork.Sizing = value;
            if (previous != value)
            {
                SetImageViewport(1, default);
                NotifyDesignPresentationChanged();
            }
        }
    }

    /// <summary>Handles the content change before public handlers.</summary>
    protected virtual ValueTask OnSourceChanged(EventArgs e) => default;

    /// <summary>Gets or sets whether touch panning and magnification may change the image viewport.</summary>
    public bool PanAndZoom
    {
        get => _panAndZoom;
        set
        {
            if (!Set(ref _panAndZoom, value, Affects.Paint)) { return; }
            if (!value) { SetImageViewport(1, default); }
        }
    }

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => _panAndZoom && Source is not null
        ? TouchGestures.Pan | TouchGestures.Pinch | TouchGestures.Magnify : TouchGestures.None;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (!_panAndZoom || gesture.Kind is not (TouchGestures.Pinch or TouchGestures.Magnify)) { return; }
        var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            _gestureZoom = _zoom;
            _zoomAnchor = new((point.X - _translation.X) / _zoom, (point.Y - _translation.Y) / _zoom);
        }
        else if (gesture.Phase == TouchGesturePhase.Updated && float.IsFinite(gesture.Scale))
        {
            float zoom = Math.Clamp(_gestureZoom * gesture.Scale, 1, 8);
            SetImageViewport(zoom, new(point.X - _zoomAnchor.X * zoom, point.Y - _zoomAnchor.Y * zoom));
        }
    }

    internal override PointF ConsumeTouchPan(PointF amount)
    {
        if (!_panAndZoom) { return amount; }
        var before = _translation;
        SetImageViewport(_zoom, new(before.X - amount.X, before.Y - amount.Y));
        return new(amount.X + _translation.X - before.X, amount.Y + _translation.Y - before.Y);
    }

    private void SetImageViewport(float zoom, PointF translation)
    {
        _zoom = zoom;
        _translation = new(Math.Clamp(translation.X, LocalBounds.Width * (1 - zoom), 0),
            Math.Clamp(translation.Y, LocalBounds.Height * (1 - zoom), 0));
        _artwork.SetViewport(zoom, _translation);
    }

    private void NotifyDesignPresentationChanged() => Window?.ActiveDesignSurface?.ImagePresentationChanged?.Invoke(this);

    private ValueTask DeliverSourceChanged(object sender, EventArgs args) => OnSourceChanged(args);
}
