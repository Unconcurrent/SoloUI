using System.Buffers.Binary;
using System.Numerics;
using SoloUI.Input;

namespace SoloUI.Platform.X11;

internal static class X11ScrollValues
{
    internal static PointerDeviceKind Classify(ReadOnlySpan<byte> name, uint type, uint mouse, uint trackpad)
    {
        // XWayland's virtual pointer can aggregate mice and touchpads.
        if (type == 0 || name.StartsWith("xwayland-"u8) || name.IndexOf("XTEST"u8) >= 0)
        {
            return PointerDeviceKind.Unknown;
        }
        return type == mouse ? PointerDeviceKind.Mouse : type == trackpad ? PointerDeviceKind.Trackpad : PointerDeviceKind.Unknown;
    }

    internal static (float X, float Y) Read(ReadOnlySpan<byte> tail, int buttonWords, int valuatorWords,
        X11ScrollAxis? horizontal, X11ScrollAxis? vertical, uint sequence, uint time)
    {
        if (horizontal is null && vertical is null || ((long)buttonWords + valuatorWords) * 4 > tail.Length)
        {
            return default;
        }

        var masks = tail.Slice(buttonWords * 4, valuatorWords * 4);
        var values = tail[((buttonWords + valuatorWords) * 4)..];
        int count = 0;
        for (int index = 0; index < masks.Length; index += 4)
        {
            count += BitOperations.PopCount(BinaryPrimitives.ReadUInt32LittleEndian(masks[index..]));
        }
        if (count > values.Length / 8) { return default; }
        return (ReadAxis(masks, values, horizontal, sequence, time), ReadAxis(masks, values, vertical, sequence, time));
    }

    private static float ReadAxis(ReadOnlySpan<byte> masks, ReadOnlySpan<byte> values, X11ScrollAxis? axis,
        uint sequence, uint time)
    {
        if (axis is null || axis.Number >= masks.Length * 8) { return 0; }
        int word = axis.Number / 32;
        uint bit = 1u << (axis.Number % 32);
        uint current = BinaryPrimitives.ReadUInt32LittleEndian(masks[(word * 4)..]);
        if ((current & bit) == 0) { return 0; }

        int index = BitOperations.PopCount(current & (bit - 1));
        for (int earlier = 0; earlier < word; earlier++)
        {
            index += BitOperations.PopCount(BinaryPrimitives.ReadUInt32LittleEndian(masks[(earlier * 4)..]));
        }
        var native = values[(index * 8)..];
        return axis.Update(X11ScrollAxis.Fixed(BinaryPrimitives.ReadInt32LittleEndian(native),
            BinaryPrimitives.ReadUInt32LittleEndian(native[4..])), sequence, time);
    }
}
