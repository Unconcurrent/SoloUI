using OneFont.Unicode;

namespace OneFont.Shaping;

/// <summary>Arabic-style joining shaping (Arabic, Syriac, N'Ko): works out each letter's joining form and limits the form features to it.</summary>
/// <remarks>
/// Follows the OpenType script-development notes for Arabic: the joining type of each character comes from ArabicShaping.txt
/// (transparent marks are skipped when looking for the neighbors), the isol/fina/medi/init lookups run on the glyphs of their form
/// only, and the features run in the documented order: ccmp, locl, the joining forms, rlig, calt, then liga and the rest, with
/// kern, mark, mkmk and curs for positioning. The second and third forms of Syriac (fin2, fin3, med2) are listed in the order but
/// no glyph selects them, as only the Syriac Alaph letters use them.
/// </remarks>
internal sealed class ArabicShaper : ScriptShaper
{
    public static readonly ArabicShaper Instance = new();

    private const uint _isol = 1;
    private const uint _fina = 2;
    private const uint _fin2 = 4;
    private const uint _fin3 = 8;
    private const uint _medi = 16;
    private const uint _med2 = 32;
    private const uint _init = 64;

    private static readonly uint _tagIsol = Fonts.Be.Tag("isol");
    private static readonly uint _tagFina = Fonts.Be.Tag("fina");
    private static readonly uint _tagFin2 = Fonts.Be.Tag("fin2");
    private static readonly uint _tagFin3 = Fonts.Be.Tag("fin3");
    private static readonly uint _tagMedi = Fonts.Be.Tag("medi");
    private static readonly uint _tagMed2 = Fonts.Be.Tag("med2");
    private static readonly uint _tagInit = Fonts.Be.Tag("init");
    private static readonly uint _tagMset = Fonts.Be.Tag("mset");

    private static readonly uint[][] _stages =
    [
        [Tag.Ccmp, Tag.Locl, Tag.Rtlm],
        [_tagIsol, _tagFina, _tagFin2, _tagFin3, _tagMedi, _tagMed2, _tagInit],
        [Tag.Rlig],
        [Tag.Calt],
        [Tag.Liga, Tag.Clig, Tag.Rclt, _tagMset],
    ];

    public override uint[][] GsubStages => _stages;

    public override bool DefaultOn(uint tag) =>
        tag == Tag.Ccmp || tag == Tag.Locl || tag == _tagIsol || tag == _tagFina || tag == _tagFin2 || tag == _tagFin3 || tag == _tagMedi
        || tag == _tagMed2 || tag == _tagInit || tag == Tag.Rlig || tag == Tag.Calt || tag == Tag.Liga || tag == Tag.Clig
        || tag == Tag.Rclt || tag == _tagMset || tag == Tag.Kern || tag == Tag.Mark || tag == Tag.Mkmk || tag == Tag.Curs;

    public override uint FeatureMask(uint tag)
    {
        if (tag == _tagIsol)
        {
            return _isol;
        }

        if (tag == _tagFina)
        {
            return _fina;
        }

        if (tag == _tagFin2)
        {
            return _fin2;
        }

        if (tag == _tagFin3)
        {
            return _fin3;
        }

        if (tag == _tagMedi)
        {
            return _medi;
        }

        if (tag == _tagMed2)
        {
            return _med2;
        }

        return tag == _tagInit ? _init : 0;
    }

    public override uint[] ScriptTags(uint script) => [script, Tag.Arab, Tag.Dflt, Tag.DfltLower, Tag.Latn];

    /// <summary>Sets each glyph's joining form bit from the joining types of its character and its neighbors.</summary>
    public override void PrepareRun(GlyphBuffer buffer)
    {
        int n = buffer.Count;

        // The type of the nearest non-transparent character before each position, found in one pass; the next one in a second.
        JoiningType prev = JoiningType.None;
        JoiningType[]? rented = n <= 256 ? null : System.Buffers.ArrayPool<JoiningType>.Shared.Rent(n);
        Span<JoiningType> before = rented is null ? stackalloc JoiningType[n] : rented.AsSpan(0, n);
        try
        {
            for (int i = 0; i < n; i++)
            {
                before[i] = prev;
                JoiningType t = UnicodeBidi.GetJoiningType(buffer.Info[i].CodePoint);
                if (t != JoiningType.Transparent)
                {
                    prev = t;
                }
            }

            JoiningType next = JoiningType.None;
            for (int i = n - 1; i >= 0; i--)
            {
                ref GlyphInfo info = ref buffer.Info[i];
                JoiningType t = UnicodeBidi.GetJoiningType(info.CodePoint);
                if (t == JoiningType.Transparent)
                {
                    // Marks and other transparent characters have no form of their own.
                    info.Mask = 0;
                    continue;
                }

                // A character joins to the one before it if it can join backwards and that one can join forwards, and the same to the next.
                bool joinsBack = t is JoiningType.Right or JoiningType.Dual or JoiningType.Causing
                    && before[i] is JoiningType.Left or JoiningType.Dual or JoiningType.Causing;
                bool joinsNext = t is JoiningType.Left or JoiningType.Dual or JoiningType.Causing
                    && next is JoiningType.Right or JoiningType.Dual or JoiningType.Causing;
                info.Mask = t == JoiningType.None || t == JoiningType.Causing
                    ? 0
                    : joinsBack ? (joinsNext ? _medi : _fina) : (joinsNext ? _init : _isol);
                next = t;
            }
        }
        finally
        {
            if (rented is not null)
            {
                System.Buffers.ArrayPool<JoiningType>.Shared.Return(rented);
            }
        }
    }
}

