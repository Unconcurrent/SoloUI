using System.Globalization;
using System.Text;
using static SoloUI.Export.PdfObjects;

namespace SoloUI.Export;

// A Type 3 glyph can declare its own text displacement while drawing the unchanged embedded face.
// A Form keeps directional clusters separate during extraction without letting a reader infer spaces
// from the signed advance of the preceding cluster. Each Form is reused at its painted positions.
internal sealed class PdfDirectionalFont(PdfObjects objects, PdfFont original)
{
    private readonly Dictionary<(int Code, string Text, double Step), int> _forms = [];
    private readonly List<Subset> _subsets = [];

    internal int Form(int originalCode, string text, double step)
    {
        step = Math.Round(step, 4);
        var key = (originalCode, text, step);
        if (_forms.TryGetValue(key, out int form)) { return form; }

        if (_subsets.Count == 0 || _subsets[^1].Glyphs.Count == byte.MaxValue)
        {
            _subsets.Add(new(objects.Reserve()));
        }
        Subset subset = _subsets[^1];
        subset.Glyphs.Add(key);
        int code = subset.Glyphs.Count;
        string dictionary = FormattableString.Invariant($"""
            /Type /XObject /Subtype /Form /FormType 1 /BBox [{original.UnitBounds}]
            /Resources << /Font << /Direction {subset.Object} 0 R >> >>
            """);
        form = objects.Stream(dictionary, Ascii($"BT /Direction 1 Tf 1 0 0 1 0 0 Tm <{code:X2}> Tj ET\n"));
        _forms.Add(key, form);
        return form;
    }

    internal void Write(int originalObject)
    {
        foreach (Subset subset in _subsets)
        {
            var widths = new StringBuilder();
            var names = new StringBuilder();
            var procedures = new StringBuilder();
            string bounds = original.ThousandthBounds;
            var map = new StringBuilder("""
                /CIDInit /ProcSet findresource begin
                12 dict begin begincmap /CMapType 2 def /CMapName /SoloUIDirectional def
                /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
                1 begincodespacerange <00> <FF> endcodespacerange

                """);
            for (int index = 0; index < subset.Glyphs.Count;)
            {
                int stop = Math.Min(subset.Glyphs.Count, index + 100);
                map.Append(CultureInfo.InvariantCulture, $"{stop - index} beginbfchar\n");
                for (; index < stop; index++)
                {
                    var (code, text, step) = subset.Glyphs[index];
                    int local = index + 1;
                    string width = Number(step * 1000);
                    string commands = $"{width} 0 {bounds} d1\nBT /Original 1000 Tf 1 0 0 1 0 0 Tm <{code:X4}> Tj ET\n";
                    int procedure = objects.Stream("", Ascii(commands));
                    widths.Append(width).Append(' ');
                    names.Append(CultureInfo.InvariantCulture, $"/G{local} ");
                    procedures.Append(CultureInfo.InvariantCulture, $"/G{local} {procedure} 0 R ");
                    map.Append(CultureInfo.InvariantCulture, $"<{local:X2}> <{Unicode(text)}>\n");
                }
                map.Append("endbfchar\n");
            }
            map.Append("endcmap CMapName currentdict /CMap defineresource pop end end\n");
            int unicode = objects.Stream("", Ascii(map.ToString()));
            objects.Set(subset.Object, FormattableString.Invariant($"""
                << /Type /Font /Subtype /Type3 /FontBBox [{bounds}]
                /FontMatrix [0.001 0 0 0.001 0 0] /CharProcs << {procedures}>>
                /Encoding << /Type /Encoding /Differences [1 {names}] >> /FirstChar 1 /LastChar {subset.Glyphs.Count}
                /Widths [{widths}] /Resources << /Font << /Original {originalObject} 0 R >> >> /ToUnicode {unicode} 0 R >>
                """));
        }
    }

    private static byte[] Ascii(string value) => Encoding.ASCII.GetBytes(value);

    private sealed record Subset(int Object)
    {
        internal List<(int Code, string Text, double Step)> Glyphs { get; } = [];
    }
}
