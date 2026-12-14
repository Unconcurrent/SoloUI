using System.Globalization;
using System.Text;

namespace SoloUI.Controls.Terminal;

[Flags]
internal enum CellEffects
{
    None = 0, Bold = 1, Faint = 2, Italic = 4, Underline = 8,
    Blink = 16, Inverse = 32, Hidden = 64, Strike = 128,
}

internal enum TerminalColorKind { Default, Palette, Rgb }

internal readonly record struct TerminalColor(int Packed)
{
    // Zero is the inherited role, then all 24-bit RGB values, then the indexed palette.
    private const int _paletteStart = 0x1000001;
    internal TerminalColorKind Kind => Packed >= _paletteStart ? TerminalColorKind.Palette
        : Packed != 0 ? TerminalColorKind.Rgb : TerminalColorKind.Default;
    internal int Value => Packed >= _paletteStart ? Packed - _paletteStart : Math.Max(0, Packed - 1);

    internal static TerminalColor Palette(int value) => new(_paletteStart + Math.Clamp(value, 0, 255));

    internal static TerminalColor Rgb(int red, int green, int blue) =>
        new(1 + (Math.Clamp(red, 0, 255) << 16 | Math.Clamp(green, 0, 255) << 8 | Math.Clamp(blue, 0, 255)));
}

internal enum UnderlineKind : byte { None, Single, Double, Curly, Dotted, Dashed }

internal readonly record struct CellUnderline(UnderlineKind Kind, TerminalColor Color);
internal sealed record CellAnnotation(string? Link, CellUnderline Underline, string? OutputDirectory);

internal readonly record struct CellStyle(TerminalColor Foreground, TerminalColor Background, CellEffects Effects,
    CellUnderline Underline = default);

[Flags]
internal enum SelectionMarks : byte { None = 0, Text = 1, Anchor = 2, Extent = 4 }

internal readonly record struct TerminalCell
{
    private const ulong _colorMask = (1UL << 25) - 1;
    private const int _backgroundShift = 25;
    private const int _effectsShift = 50;
    private const int _widthShift = 58;
    private const int _marksShift = 60;
    private const ulong _styleMask = (1UL << _widthShift) - 1;
    private const ulong _widthMask = 3UL << _widthShift;
    private const ulong _marksMask = 7UL << _marksShift;
    private readonly ulong _packed;

    private readonly object? _annotation;

    internal TerminalCell(string? text, CellStyle style, byte width, string? link = null, SelectionMarks marks = SelectionMarks.None)
        : this(text, style, width, Annotate(link, style.Underline), marks) { }

    internal TerminalCell(string? text, CellStyle style, byte width, object? annotation, SelectionMarks marks)
    {
        Text = text;
        _annotation = annotation;
        _packed = (uint)style.Foreground.Packed | ((ulong)style.Background.Packed << _backgroundShift) |
            ((ulong)(byte)style.Effects << _effectsShift);
        Width = width;
        Marks = marks;
    }

    internal static object? Annotate(string? link, CellUnderline underline, string? directory = null) =>
        underline == default && directory is null ? link : new CellAnnotation(link, underline, directory);

    internal string? Text { get; init; }
    internal string? Link => _annotation is CellAnnotation annotation ? annotation.Link : _annotation as string;
    internal object? Annotation => _annotation;
    internal string? OutputDirectory => (_annotation as CellAnnotation)?.OutputDirectory;
    internal CellUnderline Underline => _annotation is CellAnnotation annotation ? annotation.Underline : default;

    internal CellStyle Style =>
        new(new((int)(_packed & _colorMask)), new((int)((_packed >> _backgroundShift) & _colorMask)),
            (CellEffects)(byte)(_packed >> _effectsShift), Underline);

    internal byte Width
    {
        get => (byte)((_packed & _widthMask) >> _widthShift);
        init => _packed = (_packed & ~_widthMask) | ((ulong)value << _widthShift);
    }

    internal SelectionMarks Marks
    {
        get => (SelectionMarks)((_packed & _marksMask) >> _marksShift);
        init => _packed = (_packed & ~_marksMask) | ((ulong)value << _marksShift);
    }

    internal bool Selected => (Marks & SelectionMarks.Text) != 0;
    internal bool HasDefaultStyle => (_packed & _styleMask) == 0 && Underline == default;
    internal bool Continuation => Width == 0 && Text is not null;
    internal bool Blank => Text is null;
    internal static TerminalCell Empty(CellStyle style) => new(null, style, 1);
}

internal static partial class TerminalWidth
{
    internal static int Of(Rune rune)
    {
        if (rune.IsAscii) { return 1; }
        if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or
            UnicodeCategory.Format) { return 0; }
        int value = rune.Value;
        int high = _wide.Length / 2 - 1;
        int low = 0;
        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            int range = mid * 2;
            if (value < _wide[range]) { high = mid - 1; }
            else if (value > _wide[range + 1]) { low = mid + 1; }
            else { return 2; }
        }
        return 1;
    }
}
