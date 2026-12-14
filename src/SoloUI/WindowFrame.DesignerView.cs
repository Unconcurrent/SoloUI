using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private Bitmap? _designerImage;
    private Canvas? _designerCanvas;
    private ulong _designerPaintVersion;
    private DesignSurface.Viewport _paintedDesignerView;
    private bool _designerViewChanged;
    private Rectangle[]? _designerDamage;

    private bool IsDesignerViewZoomed => _host.Window?.ActiveDesignSurface?.View.IsZoomed == true;

    internal void InvalidateDesignerView()
    {
        if ((_host.Native is IDirectRasterSurface && _usesDirectRaster == IsDesignerViewZoomed)
            || (_host.Native?.PresentsStraightRgba == true && StraightRgba == IsDesignerViewZoomed))
        {
            InvalidateGeometry();
            _host.Root.RequestFrame();
            return;
        }
        if (_image is null) { return; }
        _designerViewChanged = true;
        IsPresentationPending = true;
        _host.Root.RequestFrame();
    }

    private ReadOnlySpan<byte> ReadViewPixels(Bitmap content, PresentationTracker tracker)
    {
        var view = _host.Window?.ActiveDesignSurface?.View ?? default;
        if (!view.IsZoomed)
        {
            if (_designerViewChanged) { tracker.AddDamage([new Rectangle(0, 0, content.Width, content.Height)]); }
            RetireDesignerImage();
            _designerViewChanged = false;
            return content.Pixels;
        }
        if (_designerImage is not { } viewImage || viewImage.Width != content.Width || viewImage.Height != content.Height)
        {
            _designerImage?.Dispose();
            _designerImage = new Bitmap(content.Width, content.Height);
            _designerCanvas = new Canvas(_designerImage) { StraightRgba = _host.Native?.PresentsStraightRgba == true };
            _designerViewChanged = true;
        }
        if (_designerCanvas is not { } camera || _designerImage is not { } output) { return content.Pixels; }
        if (_designerViewChanged || _paintedDesignerView != view || _designerPaintVersion != PaintVersion)
        {
            var bounds = new Rectangle(0, 0, output.Width, output.Height);
            output.WritablePixels.Clear();
            var damage = _designerDamage ??= new Rectangle[1];
            damage[0] = bounds;
            camera.BeginPaint(Point.Empty, 1, damage);
            try
            {
                camera.DrawImage(content, view.Target(bounds.Size, _host.Root.Scale));
                camera.EndPaint();
            }
            finally { camera.AbortPaint(); }
            tracker.AddDamage([bounds]);
            _designerViewChanged = false;
            _paintedDesignerView = view;
            _designerPaintVersion = PaintVersion;
        }
        return output.Pixels;
    }

    private void RetireDesignerImage()
    {
        _designerImage?.Dispose();
        _designerImage = null;
        _designerCanvas = null;
    }
}
