using System.Globalization;
using System.Text;
using OneFont;

namespace SoloUI.Export;

internal sealed class PdfDocument
{
    private readonly PdfObjects _objects = new();
    private readonly Dictionary<FontFace, PdfFont> _fonts = [];
    private readonly Dictionary<PdfFont, PdfDirectionalFont> _directional = [];
    private readonly List<PdfPageCapture> _pages = [];
    private int _catalogue;

    internal PdfPageCapture BeginPage(PdfGeometry geometry, int pageNumber)
    {
        var page = new PdfPageCapture(this, _objects, geometry, pageNumber);
        _pages.Add(page);
        return page;
    }

    internal PdfFont Font(FontFace face, int page, string? control)
    {
        if (_fonts.TryGetValue(face, out PdfFont? font)) { return font; }
        font = new(face, _fonts.Count + 1, page, control);
        _fonts.Add(face, font);
        return font;
    }

    internal void Seal(CancellationToken cancellationToken)
    {
        var fonts = new StringBuilder();
        foreach (var font in _fonts.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int fontObject = font.Write(_objects);
            if (_directional.TryGetValue(font, out var directional)) { directional.Write(fontObject); }
            fonts.Append(CultureInfo.InvariantCulture, $"/F{font.Number} {fontObject} 0 R ");
        }
        int tree = _objects.Reserve();
        var kids = new StringBuilder();
        foreach (var page in _pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            kids.Append(CultureInfo.InvariantCulture, $"{page.Write(tree, fonts.ToString())} 0 R ");
        }
        _objects.Set(tree, FormattableString.Invariant($"<< /Type /Pages /Kids [{kids}] /Count {_pages.Count} >>"));
        _catalogue = _objects.Add(FormattableString.Invariant($"<< /Type /Catalog /Pages {tree} 0 R >>"));
    }

    internal ValueTask<long> WriteAsync(Stream stream, CancellationToken cancellationToken,
        CancellationToken outputLifetime = default) =>
        _objects.WriteAsync(stream, _catalogue, cancellationToken, outputLifetime);

    internal int DirectionalForm(PdfFont font, int code, string text, double advance)
    {
        if (!_directional.TryGetValue(font, out var directional))
        {
            directional = new(_objects, font);
            _directional.Add(font, directional);
        }
        return directional.Form(code, text, advance);
    }
}
