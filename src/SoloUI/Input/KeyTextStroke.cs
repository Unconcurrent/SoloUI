namespace SoloUI.Input;

[Flags]
internal enum KeyboardLocks : byte { None = 0, Caps = 1, Num = 2 }

internal readonly record struct KeyTextStroke(int Code, int Shifted, KeyboardLocks Locks)
{
    internal uint NativeCode { get; init; }
    internal uint NativeSymbol { get; init; }
    internal bool NativeComposition { get; init; }
}
