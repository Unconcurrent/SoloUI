using SoloUI.Drawing;

namespace SoloUI.Export;

internal sealed partial class HtmlPageCapture
{
    private static string EncodePng(Bitmap image)
    {
        using var png = new MemoryStream();
        image.SavePng(png);
        return Convert.ToBase64String(png.GetBuffer().AsSpan(0, (int)png.Length));
    }
}
