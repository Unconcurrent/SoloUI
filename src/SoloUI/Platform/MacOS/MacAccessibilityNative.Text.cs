using System.Runtime.InteropServices;
using SoloUI.Text;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static bool InstallText(nint type)
    {
        const string range = "{_NSRange=QQ}";
        nint frame = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? (nint)(delegate* unmanaged<MacRect*, nint, nint, MacRange, void>)&TextFrameIntel
            : (nint)(delegate* unmanaged<nint, nint, MacRange, MacRect>)&TextFrameArm;
        return Add(type, "accessibilityNumberOfCharacters", (nint)(delegate* unmanaged<nint, nint, nint>)&TextNumber, "q@:")
            && Add(type, "accessibilityInsertionPointLineNumber", (nint)(delegate* unmanaged<nint, nint, nint>)&TextNumber, "q@:")
            && Add(type, "accessibilitySelectedText", (nint)(delegate* unmanaged<nint, nint, nint>)&SelectedText, "@@:")
            && Add(type, "accessibilitySelectedTextRange", (nint)(delegate* unmanaged<nint, nint, MacRange>)&TextRange, range + "@:")
            && Add(type, "accessibilityVisibleCharacterRange",
                (nint)(delegate* unmanaged<nint, nint, MacRange>)&TextRange, range + "@:")
            && Add(type, "setAccessibilitySelectedTextRange:",
                (nint)(delegate* unmanaged<nint, nint, MacRange, void>)&SetTextRange, "v@:" + range)
            && Add(type, "accessibilityRangeForLine:", (nint)(delegate* unmanaged<nint, nint, nint, MacRange>)&RangeFor, range + "@:q")
            && Add(type, "accessibilityRangeForIndex:", (nint)(delegate* unmanaged<nint, nint, nint, MacRange>)&RangeFor, range + "@:q")
            && Add(type, "accessibilityRangeForPosition:",
                (nint)(delegate* unmanaged<nint, nint, MacPoint, MacRange>)&RangeAt, range + "@:{CGPoint=dd}")
            && Add(type, "accessibilityLineForIndex:", (nint)(delegate* unmanaged<nint, nint, nint, nint>)&LineForIndex, "q@:q")
            && Add(type, "accessibilityStringForRange:",
                (nint)(delegate* unmanaged<nint, nint, MacRange, nint>)&StringForRange, "@@:" + range)
            && Add(type, "accessibilityFrameForRange:", frame, "{CGRect={CGPoint=dd}{CGSize=dd}}@:" + range);
    }

    private static TextInputRange? ValidRange(MacRange range, DescriptionText text) =>
        MacTextInput.TryRange(range, text.Source.GetText(), out var valid) ? valid : null;

    private static MacRange NativeRange(TextInputRange? range) =>
        range is { } value ? new((nuint)value.Start, (nuint)value.Length) : MacTextInput.NotFound;

    [UnmanagedCallersOnly]
    private static nint TextNumber(nint self, nint command) => Query(self, command, static (node, selector) =>
        node.TextSubject() is not { } text ? nint.MaxValue :
        _names[selector] == "accessibilityNumberOfCharacters" ? text.Source.Length : text.CaretLine, nint.MaxValue);

    [UnmanagedCallersOnly]
    private static nint SelectedText(nint self, nint command) => Query(self, 0, static (node, _) =>
    {
        if (node.TextSubject() is not { } text) { return (nint)0; }
        var range = text.Selection;
        return Text(text.Source.GetText()[range.Start..range.End]);
    }, (nint)0);

    [UnmanagedCallersOnly]
    private static MacRange TextRange(nint self, nint command) => Query(self, command, static (node, selector) =>
    {
        if (node.TextSubject() is not { } text) { return MacTextInput.NotFound; }
        if (_names[selector] == "accessibilityVisibleCharacterRange") { return NativeRange(text.Visible); }
        var range = text.Selection;
        return new((nuint)range.Start, (nuint)(range.End - range.Start));
    }, MacTextInput.NotFound);

    [UnmanagedCallersOnly]
    private static void SetTextRange(nint self, nint command, MacRange range) => Query(self, range, static (node, value) =>
        node.TextSubject() is { } text && ValidRange(value, text) is { } valid && node.SelectText(text, valid), false);

    [UnmanagedCallersOnly]
    private static MacRange RangeFor(nint self, nint command, nint index) => Query(self, (command, index), static (node, call) =>
    {
        if (call.index < 0 || call.index > int.MaxValue || node.TextSubject() is not { } text) { return MacTextInput.NotFound; }
        int number = (int)call.index;
        if (_names[call.command] == "accessibilityRangeForLine:") { return NativeRange(text.Line(number)); }
        return number <= text.Source.Length ? NativeRange(text.Character(number)) : MacTextInput.NotFound;
    }, MacTextInput.NotFound);

    [UnmanagedCallersOnly]
    private static MacRange RangeAt(nint self, nint command, MacPoint point) => Query(self, point, static (node, position) =>
        node.TextSubject() is { } text ? node.RangeAt(text, position) : MacTextInput.NotFound, MacTextInput.NotFound);

    [UnmanagedCallersOnly]
    private static nint LineForIndex(nint self, nint command, nint index) => Query(self, index, static (node, number) =>
        node.TextSubject() is { } text && number >= 0 && number <= text.Source.Length
            ? text.LineAt((int)number) : nint.MaxValue, nint.MaxValue);

    [UnmanagedCallersOnly]
    private static nint StringForRange(nint self, nint command, MacRange range) => Query(self, range, static (node, value) =>
        node.TextSubject() is { } text && ValidRange(value, text) is { } valid
            ? Text(text.Source.GetText().Substring(valid.Start, valid.Length)) : 0, (nint)0);

    private static MacRect TextFrame(nint self, MacRange range) => Query(self, range, static (node, value) =>
        node.TextSubject() is { } text && ValidRange(value, text) is { } valid ? node.TextFrame(text, valid) : default,
        default(MacRect));

    [UnmanagedCallersOnly]
    private static MacRect TextFrameArm(nint self, nint command, MacRange range) => TextFrame(self, range);

    [UnmanagedCallersOnly]
    private static void TextFrameIntel(MacRect* frame, nint self, nint command, MacRange range) => *frame = TextFrame(self, range);
}
