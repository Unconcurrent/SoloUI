using System.Globalization;
using System.Text;
using OneFont;

namespace SoloUI.Export;

internal sealed class HtmlDocument
{
    private readonly List<string> _pages = [];
    private readonly Dictionary<FontFace, int> _fonts = new(ReferenceEqualityComparer.Instance);

    internal int Font(FontFace face, int pageNumber, string? controlName)
    {
        if (_fonts.TryGetValue(face, out int id)) { return id; }
        if (!ExportFont.CanEmbedStaticTrueType(face))
        {
            throw new HtmlExportException(HtmlExportErrorKind.FontNotEmbeddable,
                $"The shaped face '{face.FamilyName}' cannot be embedded by the HTML writer.", pageNumber, controlName);
        }
        id = _fonts.Count + 1;
        _fonts.Add(face, id);
        return id;
    }

    internal void AddPage(string page) => _pages.Add(page);

    internal byte[] Encode(CancellationToken cancellationToken)
    {
        var markup = new StringBuilder("""
            <!doctype html>
            <html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Exported document</title><style>
            body{margin:0}
            .page,.scene{position:relative;overflow:hidden}
            .scene{transform-origin:top left}
            .art{position:absolute;inset:0;pointer-events:none}
            .line,.run,.link{position:absolute}
            .line{overflow:hidden;pointer-events:none}
            .run{white-space:pre;line-height:1;direction:ltr;unicode-bidi:bidi-override;pointer-events:auto;user-select:text}
            .link:focus-visible{outline:1px solid currentColor;outline-offset:-1px}

            """);
        foreach (var pair in _fonts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string font = Convert.ToBase64String(pair.Key.SourceFile.Span);
            markup.Append(CultureInfo.InvariantCulture,
                $"@font-face{{font-family:export{pair.Value};src:url(data:font/ttf;base64,{font}) format('truetype');");
            markup.Append("ascent-override:100%;descent-override:0%;line-gap-override:0%}\n");
        }
        markup.Append("</style></head><body>\n");
        foreach (string page in _pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            markup.Append(page).Append('\n');
        }
        markup.Append("</body></html>\n");
        return Encoding.UTF8.GetBytes(markup.ToString());
    }

    internal static string Number(double number) => number.ToString("0.######", CultureInfo.InvariantCulture);
}
