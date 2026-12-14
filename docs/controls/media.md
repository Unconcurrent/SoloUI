# Images and icons

`Bitmap.Decode(bytes)`, `Bitmap.Load(stream)`, `Bitmap.FromFile(path)` and `Bitmap.FromResource(type, name)` return a Result. Check `IsSuccess` before using `Value`. `Error` describes a failed import. PNG and JPEG decoding is managed. PNG supports packed, 8-bit and 16-bit samples, transparency and Adam7 interlacing. JPEG supports baseline and progressive images, grayscale and CMYK. Embedded colour profiles are ignored.

A bitmap owns premultiplied BGRA8 bytes. The raw constructor copies and validates imported bytes. `Pixels` is read-only. Dispose a bitmap after all its consumers have finished with it.

```csharp
var decoded = Bitmap.Load(stream);
if (decoded.IsSuccess)
{
    var picture = new Image { Source = decoded.Value, Sizing = ImageSizing.Fit };
    // Keep decoded.Value alive while picture uses it. Image does not dispose Source.
}
```

Image sizing controls placement inside its padding:

| Sizing | Placement |
| --- | --- |
| Fit | Keep the aspect ratio, centre the whole image inside the box. |
| Fill | Keep the aspect ratio, cover the box and crop the excess. |
| Stretch | Fill the width and height independently. |
| Original | Start at the top-left, one logical unit per source pixel, and clip. |

Disabled images mix toward the theme background while keeping their alpha. The surface caches scaled artwork, including its disabled appearance.

`Icon` is immutable and can be shared. `Icon.FromBitmap` copies the image, so later bitmap disposal has no effect on the icon. `Lucide.Get("search")` loads a bundled catalogue icon; `Lucide.Names` lists the available names. Catalogue strokes stay 1.75 logical pixels thick at any requested size.

```csharp
Icon search = Lucide.Get("search");
// In a paint callback:
p.Canvas.DrawIcon(search, new(8, 8, p.Theme.Metrics.IconSize, p.Theme.Metrics.IconSize), p.Theme.Foreground);
```

DrawIcon preserves the aspect ratio and centres artwork in the destination. The supplied colour replaces `currentColor`; explicit SVG colours and bitmap colours stay intact. Its cache includes the icon, output size, surface scale and colour.

`Icon.FromSvg`, `Icon.FromFile` and `Icon.FromResource` return typed Results. File and resource imports use `.svg` for vector artwork; other inputs are identified as PNG or JPEG by signature.

`Origin` gives design tools the file, resource, catalogue name or SVG source that recreates the artwork. `Image.Source` and `Window.Icon` are references in their design tables. Multiple controls can refer to one asset. Bitmap artwork made from anonymous bytes or modified after decoding needs to be saved as an asset before it can be reconstructed from a file or resource.

The SVG importer supports paths, rectangles, rounded rectangles, circles, ellipses, lines, polylines, polygons, groups, affine transforms, solid fills, strokes and currentColor. Path commands include arcs and smooth curves. Ordinary SVG strokes follow their transforms. Text, CSS, gradients, filters, animation, external references and group opacity other than one are unsupported and return an import error. Imported Lucide SVG follows ordinary SVG rules; the fixed catalogue stroke belongs to Lucide.Get.
