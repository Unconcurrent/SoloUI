using System.Drawing;
using SoloUI.Controls;
using SoloUI.Platform;

namespace SoloUI.Inspection;

public sealed partial class InspectorSession
{
    /// <summary>Captures a presented control or surface region as PNG with sensitive subtrees masked.</summary>
    /// <param name="target">The control, row or window to capture.</param>
    /// <param name="region">An optional crop in surface logical units.</param>
    /// <param name="changedOnly">Uses the last presented damage, supported by the in-memory provider.</param>
    /// <returns>The capture or a typed refusal when a complete presented image is unavailable.</returns>
    /// <remarks>Native HTML layers require the browser client's complete-page capture, not this CPU image.</remarks>
    public Result<InspectorCapture, InspectorException> Capture(InspectorTarget target, InspectorBounds? region = null,
        bool changedOnly = false) => Run(() =>
    {
        Validate(target);
        var control = target.Control;
        var host = control.Surface?.Host ?? throw Failure("StaleTarget", "The showing retired.");
        var frame = host.Frame;
        if (frame.Image is not { } image || !frame.HasPresentedImage || frame.IsPresentationPending ||
            frame.PresentedPaintVersion == 0 ||
            frame.PresentedPaintVersion != frame.PaintVersion)
        { throw Failure("NotPresented", "The latest raster has not been successfully presented."); }
        if (HasNativeContent(host.Root.Root))
        { throw Failure("NativeContent", "Use the browser client capture to include native HTML layers."); }
        var state = State(target);
        var bounds = region ?? state.Bounds;
        if (!float.IsFinite(bounds.X) || !float.IsFinite(bounds.Y) || !float.IsFinite(bounds.Width) ||
            !float.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0)
        { throw Failure("InvalidValue", "Capture bounds must be positive and finite."); }
        float scale = host.Configuration.Scale;
        var crop = Rectangle.Intersect(new(0, 0, image.Width, image.Height), Pixels(bounds, scale));
        if (changedOnly)
        {
            if (host.Native is not IInspectorSurface { InspectorDamage: { } changedDamage })
            { throw Failure("Unavailable", "This provider does not expose last-presented damage."); }
            var damage = Rectangle.Empty;
            foreach (var changed in changedDamage)
            { damage = damage.IsEmpty ? changed : Rectangle.Union(damage, changed); }
            crop = Rectangle.Intersect(crop, damage);
        }
        if (crop.IsEmpty) { throw Failure("EmptyCapture", "The requested region has no presented pixels."); }
        var pixels = new byte[checked(crop.Width * crop.Height * 4)];
        for (int y = 0; y < crop.Height; y++)
        {
            image.Pixels.Slice(((y + crop.Y) * image.Width + crop.X) * 4, crop.Width * 4)
                .CopyTo(pixels.AsSpan(y * crop.Width * 4));
        }
        if (frame.StraightRgba) { Drawing.PixelOperations.ToBitmapPixels(pixels); }
        Mask(host.Root.Root, crop, scale, pixels);
        var actual = new InspectorBounds(crop.X / scale, crop.Y / scale, crop.Width / scale, crop.Height / scale);
        return new InspectorCapture(InspectorPng.Encode(crop.Width, crop.Height, pixels), actual, scale, frame.PresentedPaintVersion);
    });

    private static bool HasNativeContent(Control control)
    {
        if (control is WebView && control.IsVisibleInTree) { return true; }
        foreach (var child in control.Children) { if (HasNativeContent(child)) { return true; } }
        return false;
    }

    private void Mask(Control control, Rectangle crop, float scale, Span<byte> pixels)
    {
        if (Sensitive(control))
        {
            var origin = control.WindowOrigin;
            var bounds = Pixels(new(origin.X, origin.Y, control.Bounds.Width, control.Bounds.Height), scale);
            var mask = Rectangle.Intersect(crop, bounds);
            for (int y = mask.Top; y < mask.Bottom; y++)
            {
                for (int x = mask.Left; x < mask.Right; x++)
                {
                    int offset = ((y - crop.Y) * crop.Width + x - crop.X) * 4;
                    pixels.Slice(offset, 3).Clear();
                    pixels[offset + 3] = 255;
                }
            }
            return;
        }
        foreach (var child in control.Children) { Mask(child, crop, scale, pixels); }
    }

    private static Rectangle Pixels(InspectorBounds bounds, float scale)
    {
        int left = (int)MathF.Floor(bounds.X * scale);
        int top = (int)MathF.Floor(bounds.Y * scale);
        return Rectangle.FromLTRB(left, top, (int)MathF.Ceiling((bounds.X + bounds.Width) * scale),
            (int)MathF.Ceiling((bounds.Y + bounds.Height) * scale));
    }
}
