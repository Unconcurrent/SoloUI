using OneFont.Fonts;
using OneFont.Unicode;

namespace OneFont.Shaping;

/// <summary>
/// Shaping for the nine Indic scripts (Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Tamil, Telugu, Kannada, Malayalam) following
/// Microsoft's OpenType script-development documents: syllables are found from character classes, split vowel signs are decomposed,
/// the base consonant is found with the font's own help (a consonant that forms a below-base or post-base form cannot be the base),
/// glyphs are put in reordering classes before the localized and basic forms run one feature at a time, and the pre-base matra, reph
/// and pre-base reordering Ra are moved to their final places before the presentation forms run on the whole syllable.
/// </summary>
/// <remarks>
/// Script tags: the "new" v2 tags (dev2, bng2, ...) are used when the font has them, then the v1 tags with the same processing. The
/// document's separate handling of v1 fonts (basic features applied to consonant + halant pairs only) is not reproduced.
/// A mark with no base gets a dotted circle (U+25CC) when the font has one. Syllables longer than <see cref="SyllableSupport.MaxSyllable"/>
/// glyphs are cut, which bounds every per-syllable step. Line breaking is not affected: it stays UAX #14 (see the text documentation).
/// </remarks>
internal sealed class IndicShaper : ScriptShaper
{
    // The feature stages, in application order. The localized and basic forms run one at a time.
    internal const int StLocl = 0, StNukt = 1, StAkhn = 2, StRphf = 3, StRkrf = 4, StPref = 5, StBlwf = 6, StAbvf = 7, StHalf = 8,
        StPstf = 9, StVatu = 10, StCjct = 11, StInit = 12;

    // Per-glyph feature bits: a feature with a bit only starts at glyphs carrying it.
    private const uint _bitRphf = 1, _bitPref = 2, _bitBlwf = 4, _bitAbvf = 8, _bitHalf = 16, _bitPstf = 32, _bitInit = 64;

    private static readonly uint _tagNukt = Fonts.Be.Tag("nukt");
    private static readonly uint _tagAkhn = Fonts.Be.Tag("akhn");
    private static readonly uint _tagRphf = Fonts.Be.Tag("rphf");
    private static readonly uint _tagRkrf = Fonts.Be.Tag("rkrf");
    private static readonly uint _tagPref = Fonts.Be.Tag("pref");
    private static readonly uint _tagBlwf = Fonts.Be.Tag("blwf");
    private static readonly uint _tagAbvf = Fonts.Be.Tag("abvf");
    private static readonly uint _tagHalf = Fonts.Be.Tag("half");
    private static readonly uint _tagPstf = Fonts.Be.Tag("pstf");
    private static readonly uint _tagVatu = Fonts.Be.Tag("vatu");
    private static readonly uint _tagCjct = Fonts.Be.Tag("cjct");
    private static readonly uint _tagInit = Fonts.Be.Tag("init");
    private static readonly uint _tagPres = Fonts.Be.Tag("pres");
    private static readonly uint _tagAbvs = Fonts.Be.Tag("abvs");
    private static readonly uint _tagBlws = Fonts.Be.Tag("blws");
    private static readonly uint _tagPsts = Fonts.Be.Tag("psts");
    private static readonly uint _tagHaln = Fonts.Be.Tag("haln");
    private static readonly uint _tagDist = Fonts.Be.Tag("dist");
    private static readonly uint _tagAbvm = Fonts.Be.Tag("abvm");
    private static readonly uint _tagBlwm = Fonts.Be.Tag("blwm");

    private static readonly uint[][] _stages =
    [
        [Tag.Ccmp, Tag.Locl],
        [_tagNukt],
        [_tagAkhn],
        [_tagRphf],
        [_tagRkrf],
        [_tagPref],
        [_tagBlwf],
        [_tagAbvf],
        [_tagHalf],
        [_tagPstf],
        [_tagVatu],
        [_tagCjct],
        [_tagInit],
        [_tagPres, _tagAbvs, _tagBlws, _tagPsts, _tagHaln, Tag.Calt, Tag.Clig],
    ];

    // Reordering classes inside a syllable, in the order the glyphs end up (the document's "reordering classes").
    private const byte _posStart = 0, _posReph = 1, _posPreM = 2, _posPreC = 3, _posBase = 4, _posAfterMain = 5, _posAboveC = 6,
        _posBeforeSub = 7, _posBelowC = 8, _posAfterSub = 9, _posBeforePost = 10, _posPostC = 11, _posAfterPost = 12, _posFinal = 13, _posSmVd = 14;

    // Character classes of the syllable grammar.
    private const byte _catOther = 0, _catC = 1, _catRa = 2, _catV = 3, _catN = 4, _catH = 5, _catZwnj = 6, _catZwj = 7, _catM = 8, _catSm = 9,
        _catVd = 10, _catGb = 11;

    private static readonly IndicShaper?[] _instances = new IndicShaper?[10];

    private readonly ShapedScript _script;
    private readonly int _block;
    private readonly byte _rephClass;
    private readonly bool _matrasAfterSub;
    private readonly bool _rephNeedsJoiner;
    private readonly uint _v2;
    private readonly uint _v1;

    private IndicShaper(ShapedScript script)
    {
        _script = script;
        int index = (int)script - 1;
        _block = 0x900 + (0x80 * index);
        (_rephClass, _matrasAfterSub, _rephNeedsJoiner) = script switch
        {
            ShapedScript.Devanagari => (_posBeforePost, true, false),
            ShapedScript.Gujarati => (_posBeforePost, true, false),
            ShapedScript.Bengali => (_posAfterSub, false, false),
            ShapedScript.Gurmukhi => (_posBeforeSub, false, false),
            ShapedScript.Oriya => (_posAfterMain, false, false),
            ShapedScript.Tamil => (_posBeforeSub, false, false),
            ShapedScript.Telugu => (_posAfterPost, false, false),
            ShapedScript.Kannada => (_posAfterPost, false, false),
            _ => (_posAfterMain, false, true), // Malayalam: the reph (chillu r) is requested with a joiner
        };
        (_v2, _v1) = script switch
        {
            ShapedScript.Devanagari => (Fonts.Be.Tag("dev2"), Fonts.Be.Tag("deva")),
            ShapedScript.Bengali => (Fonts.Be.Tag("bng2"), Fonts.Be.Tag("beng")),
            ShapedScript.Gurmukhi => (Fonts.Be.Tag("gur2"), Fonts.Be.Tag("guru")),
            ShapedScript.Gujarati => (Fonts.Be.Tag("gjr2"), Fonts.Be.Tag("gujr")),
            ShapedScript.Oriya => (Fonts.Be.Tag("ory2"), Fonts.Be.Tag("orya")),
            ShapedScript.Tamil => (Fonts.Be.Tag("tml2"), Fonts.Be.Tag("taml")),
            ShapedScript.Telugu => (Fonts.Be.Tag("tel2"), Fonts.Be.Tag("telu")),
            ShapedScript.Kannada => (Fonts.Be.Tag("knd2"), Fonts.Be.Tag("knda")),
            _ => (Fonts.Be.Tag("mlm2"), Fonts.Be.Tag("mlym")),
        };
    }

    /// <summary>The shaper for an Indic script, or null when <paramref name="script"/> is not one of the nine.</summary>
    public static IndicShaper? For(ShapedScript script)
    {
        if (script < ShapedScript.Devanagari || script > ShapedScript.Malayalam)
        {
            return null;
        }

        return _instances[(int)script] ??= new IndicShaper(script);
    }

    private int RaCp => _block + 0x30;

    private int ViramaCp => _block + 0x4D;

    public override uint[][] GsubStages => _stages;

    public override bool KeepsJoiners => true;

    public override bool Reorders => true;

    public override uint[] ScriptTags(uint script) => [_v2, _v1, Tag.Dflt, Tag.DfltLower, Tag.Latn];

    public override bool DefaultOn(uint tag) =>
        tag == Tag.Ccmp || tag == Tag.Locl || tag == _tagNukt || tag == _tagAkhn || tag == _tagRphf || tag == _tagRkrf || tag == _tagPref
        || tag == _tagBlwf || tag == _tagAbvf || tag == _tagHalf || tag == _tagPstf || tag == _tagVatu || tag == _tagCjct || tag == _tagInit
        || tag == _tagPres || tag == _tagAbvs || tag == _tagBlws || tag == _tagPsts || tag == _tagHaln || tag == Tag.Calt || tag == Tag.Clig
        || tag == Tag.Kern || tag == _tagDist || tag == _tagAbvm || tag == _tagBlwm || tag == Tag.Mark || tag == Tag.Mkmk || tag == Tag.Curs;

    public override uint FeatureMask(uint tag)
    {
        if (tag == _tagRphf)
        {
            return _bitRphf;
        }

        if (tag == _tagPref)
        {
            return _bitPref;
        }

        if (tag == _tagBlwf)
        {
            return _bitBlwf;
        }

        if (tag == _tagAbvf)
        {
            return _bitAbvf;
        }

        if (tag == _tagHalf)
        {
            return _bitHalf;
        }

        if (tag == _tagPstf)
        {
            return _bitPstf;
        }

        return tag == _tagInit ? _bitInit : 0;
    }

    // ---- Character classes ----

    private byte Classify(int cp, IndicSyllabicCategory isc)
    {
        if (cp == 0x200D)
        {
            return _catZwj;
        }

        if (cp == 0x200C)
        {
            return _catZwnj;
        }

        switch (isc)
        {
            case IndicSyllabicCategory.Consonant:
            case IndicSyllabicCategory.ConsonantDead:
            case IndicSyllabicCategory.ConsonantFinal:
            case IndicSyllabicCategory.ConsonantHeadLetter:
            case IndicSyllabicCategory.ConsonantInitialPostfixed:
            case IndicSyllabicCategory.ConsonantMedial:
            case IndicSyllabicCategory.ConsonantPrefixed:
            case IndicSyllabicCategory.ConsonantSubjoined:
            case IndicSyllabicCategory.ConsonantWithStacker:
            case IndicSyllabicCategory.ConsonantPrecedingRepha:
            case IndicSyllabicCategory.ConsonantSucceedingRepha:
                return cp == RaCp || cp == 0x9F0 ? _catRa : _catC;
            case IndicSyllabicCategory.Nukta:
                return _catN;
            case IndicSyllabicCategory.Virama:
            case IndicSyllabicCategory.PureKiller:
            case IndicSyllabicCategory.ConsonantKiller:
            case IndicSyllabicCategory.InvisibleStacker:
                return _catH;
            case IndicSyllabicCategory.Vowel:
            case IndicSyllabicCategory.VowelIndependent:
                return _catV;
            case IndicSyllabicCategory.VowelDependent:
                return _catM;
            case IndicSyllabicCategory.Bindu:
            case IndicSyllabicCategory.Visarga:
            case IndicSyllabicCategory.SyllableModifier:
            case IndicSyllabicCategory.ToneMark:
            case IndicSyllabicCategory.GeminationMark:
            case IndicSyllabicCategory.ModifyingLetter:
                return _catSm;
            case IndicSyllabicCategory.CantillationMark:
                return _catVd;
            case IndicSyllabicCategory.ConsonantPlaceholder:
                return _catGb;
            default:
                return _catOther;
        }
    }

    // The class a dependent vowel sign or modifier is sorted into; the Devanagari and Gujarati tables put all of them after the subjoined forms.
    private byte MatraClass(IndicPositionalCategory ipc)
    {
        switch (ipc)
        {
            case IndicPositionalCategory.Left:
            case IndicPositionalCategory.VisualOrderLeft:
            case IndicPositionalCategory.TopAndLeft:
            case IndicPositionalCategory.BottomAndLeft:
            case IndicPositionalCategory.LeftAndRight:
            case IndicPositionalCategory.TopAndLeftAndRight:
            case IndicPositionalCategory.TopAndBottomAndLeft:
                return _posPreM;
        }

        if (_matrasAfterSub)
        {
            return _posAfterSub;
        }

        // Signs keep their logical order after the consonants, so every sign sorts after the post-base consonants.
        return _posAfterPost;
    }

    // ---- Building the run: decomposition, syllables, dotted circles ----

    public override GlyphBuffer? BuildRun(FontData face, ReadOnlySpan<int> codePoints, ReadOnlySpan<int> clusters)
    {
        int n = codePoints.Length;
        ShapeScratch scratch = ShapeScratch.Current;
        scratch.EnsureRun(n + (n >> 1) + 8);
        int[] cps = scratch.RunCodePoints;
        int[] cls = scratch.RunClusters;
        byte[] cat = scratch.RunCategories;
        byte[] matra = scratch.RunMatras;
        bool[] aboveSign = scratch.RunAbove;
        int m = 0;
        Span<int> stack = stackalloc int[8];
        for (int k = 0; k < n; k++)
        {
            int depth = 0;
            stack[depth++] = codePoints[k];
            while (depth > 0)
            {
                int cp = stack[--depth];
                IndicSyllabicCategory isc;
                IndicPositionalCategory ipc;
                IndicProps.Lookup(cp, out isc, out ipc);
                if (depth + 2 <= stack.Length && IndicProps.Decompose(cp, out int a, out int b)
                    && (isc == IndicSyllabicCategory.VowelDependent || face.GetGlyphIndex(cp) == 0))
                {
                    stack[depth++] = b;
                    stack[depth++] = a;
                    continue;
                }

                if (m == cps.Length)
                {
                    scratch.EnsureRun(m * 2);
                    cps = scratch.RunCodePoints;
                    cls = scratch.RunClusters;
                    cat = scratch.RunCategories;
                    matra = scratch.RunMatras;
                    aboveSign = scratch.RunAbove;
                }

                cps[m] = cp;
                cls[m] = clusters[k];
                byte c = Classify(cp, isc);
                cat[m] = c;
                matra[m] = c == _catM ? MatraClass(ipc) : c is _catSm or _catVd ? _posSmVd : (byte)0;
                // Telugu's fonts ligate an above-base sign (and the length mark that follows it in the split ai and au) with the base itself,
                // so these signs sit next to the base, ahead of its below-base forms.
                aboveSign[m] = c == _catM && _script == ShapedScript.Telugu
                    && (ipc is IndicPositionalCategory.Top or IndicPositionalCategory.Overstruck || (m > 0 && aboveSign[m - 1] && cps[m - 1] != cp));
                m++;
            }
        }

        GlyphBuffer buffer = GlyphBuffer.Rent(m + 4);
        bool circle = face.GetGlyphIndex(SyllableSupport.DottedCircle) != 0;
        int syllable = 0;
        for (int i = 0; i < m;)
        {
            int end = MatchSyllable(cat, i, m, out bool broken);
            if (end - i > SyllableSupport.MaxSyllable)
            {
                end = i + SyllableSupport.MaxSyllable;
            }

            int first = cls[i];
            if (broken && circle)
            {
                GlyphInfo dc = SyllableSupport.MakeInfo(face, SyllableSupport.DottedCircle, first, _catGb);
                dc.Syllable = syllable;
                buffer.Add(dc);
            }

            for (int j = i; j < end; j++)
            {
                GlyphInfo g = SyllableSupport.MakeInfo(face, cps[j], first, cat[j]);
                g.Pos = matra[j];
                if (aboveSign[j])
                {
                    g.Flags |= GlyphFlags.Above;
                }
                g.Syllable = syllable;
                buffer.Add(g);
            }

            syllable++;
            i = end;
        }

        return buffer;
    }

    private static bool IsCons(byte c) => c == _catC || c == _catRa;

    private static bool IsJoiner(byte c) => c == _catZwj || c == _catZwnj;

    // Finds the end of the syllable starting at i (the document's consonant, vowel-based and stand-alone clusters, and runs of
    // marks without a base, which are "broken").
    private static int MatchSyllable(byte[] c, int i, int n, out bool broken)
    {
        broken = false;
        byte k = c[i];
        if (k == _catOther || IsJoiner(k))
        {
            return i + 1;
        }

        int p;
        if (k == _catRa && i + 2 < n && c[i + 1] == _catH && (c[i + 2] == _catV || c[i + 2] == _catGb))
        {
            // A vowel-based cluster may start with Ra + halant: [Ra H] V.
            p = i + 3;
        }
        else if (IsCons(k))
        {
            p = i;
            int len = 0;
            while (p < n && IsCons(c[p]) && len++ < 32)
            {
                p++;
                if (p < n && c[p] == _catN)
                {
                    p++;
                }

                // C [N] H [joiner] C continues the cluster; C [N] [joiner] H C as well.
                int q = p;
                if (q < n && IsJoiner(c[q]) && q + 1 < n && c[q + 1] == _catH)
                {
                    q++;
                }

                if (q < n && c[q] == _catH)
                {
                    q++;
                    if (q < n && IsJoiner(c[q]))
                    {
                        q++;
                    }

                    p = q;
                    if (p < n && IsCons(c[p]))
                    {
                        continue;
                    }
                }

                break;
            }

            return Tail(c, p, n);
        }
        else if (k == _catV || k == _catGb)
        {
            p = i + 1;
        }
        else
        {
            // Marks with no base.
            broken = true;
            return Tail(c, i, n, true);
        }

        if (p < n && c[p] == _catN)
        {
            p++;
        }

        int guard = 0;
        while (p < n && guard++ < 32)
        {
            int q = p;
            if (IsJoiner(c[q]) && q + 1 < n && c[q + 1] == _catH)
            {
                q++;
            }

            if (c[q] == _catH && q + 1 < n)
            {
                int r = q + 1;
                if (IsJoiner(c[r]))
                {
                    r++;
                }

                if (r < n && IsCons(c[r]))
                {
                    p = r + 1;
                    if (p < n && c[p] == _catN)
                    {
                        p++;
                    }

                    continue;
                }
            }
            else if (c[q] == _catZwj && q + 1 < n && IsCons(c[q + 1]))
            {
                p = q + 2;
                continue;
            }

            break;
        }

        return Tail(c, p, n);
    }

    // Matras, nuktas, trailing halants and modifier signs after the base.
    private static int Tail(byte[] c, int p, int n, bool atLeastOne = false)
    {
        int start = p;
        while (p < n && (c[p] is _catM or _catN or _catH or _catSm or _catVd || (IsJoiner(c[p]) && p > start && c[p - 1] == _catH)))
        {
            p++;
        }

        return atLeastOne && p == start ? p + 1 : p;
    }

    // ---- Initial reordering ----

    public override void Prepare(ShapeContext ctx)
    {
        GlyphBuffer buffer = ctx.Buffer;
        for (int s = 0; s < buffer.Count;)
        {
            int e = SyllableSupport.SyllableEnd(buffer, s);
            if (e - s >= 1 && buffer.Info[s].Cat != _catOther)
            {
                InitialReorder(ctx, s, e);
            }

            s = e;
        }
    }

    private int HalantGlyph(ShapeContext ctx, GlyphInfo[] info, int s, int e)
    {
        for (int i = s; i < e; i++)
        {
            if (info[i].Cat == _catH)
            {
                return info[i].Glyph;
            }
        }

        return ctx.Face.GetGlyphIndex(ViramaCp);
    }

    // True if the consonant at i, preceded directly by a halant (no joiner), forms the given stage's form with it.
    private static bool FormsWithHalant(ShapeContext ctx, GlyphInfo[] info, int s, int i, int stage, int halant)
    {
        if (i - 1 < s || info[i - 1].Cat != _catH)
        {
            return false;
        }

        return SyllableSupport.Would(ctx, stage, info[i - 1].Glyph == 0 ? halant : info[i - 1].Glyph, info[i].Glyph);
    }

    private void InitialReorder(ShapeContext ctx, int s, int e)
    {
        GlyphInfo[] info = ctx.Buffer.Info;
        int halant = 0;
        bool haveHalant = false;
        int firstHead = s;

        // A leading Ra + halant may become a reph.
        bool rephCandidate = false;
        if (info[s].Cat == _catRa && s + 1 < e && info[s + 1].Cat == _catH)
        {
            bool blocked = s + 2 < e && IsJoiner(info[s + 2].Cat) && !(_rephNeedsJoiner && info[s + 2].Cat == _catZwj);
            bool needsJoiner = _rephNeedsJoiner && !(s + 2 < e && info[s + 2].Cat == _catZwj);
            if (!blocked && !needsJoiner)
            {
                halant = HalantGlyph(ctx, info, s, e);
                haveHalant = true;
                rephCandidate = SyllableSupport.Would(ctx, StRphf, info[s].Glyph, info[s + 1].Glyph);
            }
        }

        int afterReph = rephCandidate ? s + (_rephNeedsJoiner ? 3 : 2) : s;
        if (afterReph > e)
        {
            afterReph = e;
        }

        // The base: for a syllable that starts with a vowel or placeholder it is that glyph; otherwise it is found among the consonants.
        int b = -1;
        int headIdx = -1;
        for (int i = afterReph; i < e; i++)
        {
            if (info[i].Cat is _catV or _catGb)
            {
                headIdx = i;
                break;
            }

            if (IsCons(info[i].Cat))
            {
                break;
            }
        }

        int consonants = 0;
        for (int i = s; i < e; i++)
        {
            if (IsCons(info[i].Cat))
            {
                consonants++;
            }
        }

        if (rephCandidate && consonants < 2 && headIdx < 0)
        {
            rephCandidate = false;
            afterReph = s;
        }

        if (headIdx >= 0)
        {
            b = headIdx;
        }
        else
        {
            if (!haveHalant)
            {
                halant = HalantGlyph(ctx, info, s, e);
            }

            int last = -1;
            for (int i = e - 1; i >= afterReph; i--)
            {
                if (IsCons(info[i].Cat))
                {
                    last = i;
                    break;
                }
            }

            if (last < 0)
            {
                // Marks only (a broken syllable with no circle available): nothing to reorder.
                return;
            }

            int firstCons = afterReph;
            while (firstCons < e && !IsCons(info[firstCons].Cat))
            {
                firstCons++;
            }

            b = last;
            bool seenBelow = false;
            for (int i = last; i > firstCons; i--)
            {
                if (!IsCons(info[i].Cat))
                {
                    continue;
                }

                if (FormsWithHalant(ctx, info, s, i, StPref, halant) && !seenBelow)
                {
                    continue;
                }

                if (FormsWithHalant(ctx, info, s, i, StBlwf, halant))
                {
                    seenBelow = true;
                    continue;
                }

                if (!seenBelow && FormsWithHalant(ctx, info, s, i, StPstf, halant))
                {
                    continue;
                }

                b = i;
                goto found;
            }

            b = firstCons;
        found:;
        }

        // Classes.
        info[b].Flags |= GlyphFlags.Base;
        bool word = s == 0 || info[s - 1].Cat == _catOther;
        byte lastPos = _posBase;
        for (int i = s; i < e; i++)
        {
            ref GlyphInfo g = ref info[i];
            uint mask = word ? _bitInit : 0;
            if (rephCandidate && i < afterReph)
            {
                g.Pos = _posReph;
                mask |= i == s ? _bitRphf | _bitHalf : _bitHalf;
            }
            else if (i < b)
            {
                switch (g.Cat)
                {
                    case _catM:
                    case _catSm:
                    case _catVd:
                        break; // already classed
                    default:
                        g.Pos = _posPreC;
                        // A non-joiner after the halant asks for the halant form, so the consonant gets no half form.
                        if (!(IsCons(g.Cat) && HalantThenNonJoiner(info, i, e)))
                        {
                            mask |= _bitHalf;
                        }

                        break;
                }
            }
            else if (i == b)
            {
                g.Pos = _posBase;

                // Consonant + halant + joiner at the end of a syllable shows the half form.
                if (i + 2 < e + 0 && info[i + 1].Cat == _catH && info[i + 2].Cat == _catZwj)
                {
                    mask |= _bitHalf;
                }
            }
            else
            {
                mask |= _bitPref | _bitBlwf | _bitAbvf | _bitPstf;
                switch (g.Cat)
                {
                    case _catC:
                    case _catRa:
                        if (FormsWithHalant(ctx, info, s, i, StAbvf, halant))
                        {
                            lastPos = _posAboveC;
                        }
                        else if (FormsWithHalant(ctx, info, s, i, StBlwf, halant))
                        {
                            lastPos = _posBelowC;
                        }
                        else
                        {
                            lastPos = _posPostC;
                        }

                        g.Pos = lastPos;
                        break;
                    case _catH:
                    case _catN:
                    case _catZwj:
                    case _catZwnj:
                        g.Pos = lastPos;
                        break;
                    default:
                        if (g.Pos != _posPreM)
                        {
                            lastPos = g.Pos;
                        }

                        break;
                }
            }

            g.Mask = mask;
        }

        // A nukta comes before a halant it follows.
        for (int i = s + 1; i < e; i++)
        {
            if (info[i].Cat == _catN && info[i - 1].Cat == _catH && !IsJoiner(info[i - 1].Cat))
            {
                (info[i - 1], info[i]) = (info[i], info[i - 1]);
            }
        }

        if (rephCandidate)
        {
            info[s].Flags |= GlyphFlags.Reph;
        }

        SyllableSupport.SortByPos(info, s, e);
    }

    private static bool HalantThenNonJoiner(GlyphInfo[] info, int i, int e)
    {
        int j = i + 1;
        if (j < e && info[j].Cat == _catN)
        {
            j++;
        }

        return j + 1 < e && info[j].Cat == _catH && info[j + 1].Cat == _catZwnj;
    }

    // ---- Between stages ----

    public override void AfterStage(int stage, ShapeContext ctx)
    {
        GlyphBuffer buffer = ctx.Buffer;
        GlyphInfo[] info = buffer.Info;
        if (stage == StAkhn || stage == StRkrf)
        {
            // Remember the glyphs so the next stage's effect (reph formed, pre-base Ra formed) can be seen.
            for (int i = 0; i < buffer.Count; i++)
            {
                info[i].Before = info[i].Glyph;
            }

            return;
        }

        if (stage == StRphf)
        {
            // Only a reph that really formed keeps the flag; otherwise the Ra is an ordinary consonant.
            for (int i = 0; i < buffer.Count; i++)
            {
                if ((info[i].Flags & GlyphFlags.Reph) != 0 && info[i].Glyph == info[i].Before)
                {
                    info[i].Flags = (byte)(info[i].Flags & ~GlyphFlags.Reph);
                }
            }

            return;
        }

        if (stage == StPref)
        {
            for (int i = 0; i < buffer.Count; i++)
            {
                if ((info[i].Flags & GlyphFlags.Base) == 0 && (info[i].Mask & _bitPref) != 0 && info[i].Glyph != info[i].Before)
                {
                    info[i].Flags |= GlyphFlags.Pref;
                }
            }

            return;
        }

        if (stage == StCjct)
        {
            for (int s = 0; s < buffer.Count;)
            {
                int e = SyllableSupport.SyllableEnd(buffer, s);
                if (e - s > 1 && info[s].Cat != _catOther)
                {
                    FinalReorder(buffer, s, e);
                }

                s = e;
            }
        }
    }

    private static int FindBase(GlyphInfo[] info, int s, int e)
    {
        for (int i = s; i < e; i++)
        {
            if ((info[i].Flags & GlyphFlags.Base) != 0)
            {
                return i;
            }
        }

        return -1;
    }

    // The place a pre-base matra (or a pre-base Ra) goes: after the last halant that is still a glyph of its own between the start of
    // the syllable and the base (and after a joiner that follows it), or -1 when there is none.
    private static int AfterLastHalant(GlyphInfo[] info, int from, int b)
    {
        for (int i = b - 1; i >= from; i--)
        {
            if (info[i].Cat == _catH && (info[i].Flags & GlyphFlags.Pref) == 0 && (info[i].Flags & GlyphFlags.Base) == 0)
            {
                int t = i + 1;
                if (t < b && IsJoiner(info[t].Cat))
                {
                    t++;
                }

                return t;
            }
        }

        return -1;
    }

    private void FinalReorder(GlyphBuffer buffer, int s, int e)
    {
        GlyphInfo[] info = buffer.Info;
        int b = FindBase(info, s, e);
        if (b < 0)
        {
            return;
        }

        bool reph = (info[s].Flags & GlyphFlags.Reph) != 0;
        int initial = reph ? s + 1 : s;

        // Pre-base matras: initial reordering put them at the start; they now move to their place before the base.
        for (int i = initial; i < b; i++)
        {
            if (info[i].Cat == _catM && info[i].Pos == _posPreM)
            {
                int t = AfterLastHalant(info, initial, b);
                if (t < 0)
                {
                    t = initial;
                }

                if (t > i)
                {
                    SyllableSupport.MoveBefore(info, i, t);
                    b = FindBase(info, s, e);
                }

                break;
            }
        }

        // The pre-base reordering Ra.
        for (int i = b + 1; i < e; i++)
        {
            if ((info[i].Flags & GlyphFlags.Pref) != 0)
            {
                int t = AfterLastHalant(info, initial, b);
                if (t < 0)
                {
                    t = b;
                }

                SyllableSupport.MoveBefore(info, i, t);
                b = FindBase(info, s, e);
                break;
            }
        }

        // Signs above the base come right after it, ahead of its below-base forms.
        int after = b + 1;
        for (int i = b + 1; i < e; i++)
        {
            if ((info[i].Flags & GlyphFlags.Above) != 0)
            {
                SyllableSupport.MoveBefore(info, i, after);
                after++;
            }
        }

        // The reph goes to its script's place after the base.
        if (reph)
        {
            int t = e;
            for (int i = b + 1; i < e; i++)
            {
                if (info[i].Pos > _rephClass && (info[i].Flags & GlyphFlags.Pref) == 0)
                {
                    t = i;
                    break;
                }
            }

            info[s].Pos = _rephClass;
            SyllableSupport.MoveBefore(info, s, t);
        }
    }
}

