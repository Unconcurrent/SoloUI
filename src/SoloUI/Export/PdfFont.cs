using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using OneFont;

namespace SoloUI.Export;

internal sealed class PdfFont
{
    private readonly FontFace _face;
    private readonly List<(int Glyph, string Text)> _characters = [(0, string.Empty)];
    private readonly Dictionary<(int Glyph, string Text), int> _codes = [];

    internal PdfFont(FontFace face, int number, int page, string? control)
    {
        if (!ExportFont.CanEmbedStaticTrueType(face))
        {
            throw new PdfExportException(PdfExportErrorKind.FontNotEmbeddable,
                $"The shaped face '{face.FamilyName}' cannot be embedded by the PDF writer.", page, control);
        }
        _face = face;
        Number = number;
    }

    internal int Number { get; }
    internal string UnitBounds => Bounds(1);
    internal string ThousandthBounds => Bounds(1000);
    internal double Advance(int glyph) => _face.GetAdvance(glyph) / (double)_face.UnitsPerEm;

    private string Bounds(double scale)
    {
        var head = _face.GetTable("head").Span;
        double unit = scale / _face.UnitsPerEm;
        return $"{PdfObjects.Number(Read(head, 36) * unit)} {PdfObjects.Number(Read(head, 38) * unit)} " +
            $"{PdfObjects.Number(Read(head, 40) * unit)} {PdfObjects.Number(Read(head, 42) * unit)}";
    }

    internal int Code(int glyph, string text)
    {
        if (_codes.TryGetValue((glyph, text), out int code)) { return code; }
        code = _characters.Count;
        if (code > ushort.MaxValue)
        {
            throw new PdfExportException(PdfExportErrorKind.FontNotEmbeddable, "The PDF font exceeds the available character codes.");
        }
        _characters.Add((glyph, text));
        _codes.Add((glyph, text), code);
        return code;
    }

    internal int Write(PdfObjects pdf)
    {
        string name = Name(_face.PostScriptName ?? _face.FamilyName);
        int file = pdf.Stream(FormattableString.Invariant($"/Length1 {_face.SourceFile.Length}"), _face.SourceFile.Span);
        string ascent = Unit(_face.Metrics.Ascender);
        int descriptor = pdf.Add(FormattableString.Invariant($"""
            << /Type /FontDescriptor /FontName /{name} /Flags 32 /FontBBox [{ThousandthBounds}] /ItalicAngle 0
            /Ascent {ascent} /Descent {Unit(_face.Metrics.Descender)} /CapHeight {ascent} /StemV 80 /FontFile2 {file} 0 R >>
            """));
        byte[] mapping = new byte[_characters.Count * 2];
        var widths = new StringBuilder();
        for (int i = 1; i < _characters.Count; i++)
        {
            int glyph = _characters[i].Glyph;
            BinaryPrimitives.WriteUInt16BigEndian(mapping.AsSpan(i * 2), checked((ushort)glyph));
            widths.Append(Unit(_face.GetAdvance(glyph))).Append(' ');
        }
        int glyphMap = pdf.Stream("", mapping);
        int descendant = pdf.Add(FormattableString.Invariant($"""
            << /Type /Font /Subtype /CIDFontType2 /BaseFont /{name}
            /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {descriptor} 0 R
            /CIDToGIDMap {glyphMap} 0 R /W [1 [{widths}]] >>
            """));
        int unicode = pdf.Stream("", Encoding.ASCII.GetBytes(UnicodeMap()));
        return pdf.Add(FormattableString.Invariant($"""
            << /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H
            /DescendantFonts [{descendant} 0 R] /ToUnicode {unicode} 0 R >>
            """));
    }

    private string UnicodeMap()
    {
        var map = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        map.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        map.Append("/CMapName /SoloUIUnicode def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        var unicodeCodes = new List<int>();
        for (int i = 1; i < _characters.Count; i++)
        {
            if (_characters[i].Text.Length != 0) { unicodeCodes.Add(i); }
        }
        for (int start = 0; start < unicodeCodes.Count; start += 100)
        {
            int end = Math.Min(start + 100, unicodeCodes.Count);
            map.Append(CultureInfo.InvariantCulture, $"{end - start} beginbfchar\n");
            for (int i = start; i < end; i++)
            {
                int code = unicodeCodes[i];
                map.Append(CultureInfo.InvariantCulture, $"<{code:X4}> <{PdfObjects.Unicode(_characters[code].Text)}>\n");
            }
            map.Append("endbfchar\n");
        }
        map.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return map.ToString();
    }

    private string Unit(double value) => PdfObjects.Number(value * 1000 / _face.UnitsPerEm);

    private static int Read(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadInt16BigEndian(span[offset..]);

    private static string Name(string value)
    {
        var name = new StringBuilder();
        foreach (byte letter in Encoding.UTF8.GetBytes(value))
        {
            if (char.IsAsciiLetterOrDigit((char)letter) || letter is (byte)'-' or (byte)'_') { name.Append((char)letter); }
            else { name.Append(CultureInfo.InvariantCulture, $"#{letter:X2}"); }
        }
        return name.Length == 0 ? "EmbeddedFace" : name.ToString();
    }
}
