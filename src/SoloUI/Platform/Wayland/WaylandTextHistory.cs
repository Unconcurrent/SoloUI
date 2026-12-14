using System.Text;

namespace SoloUI.Platform.Wayland;

// Each commit owns the exact bounded wire text used to interpret a later Done. Allocate its arena on first use.
internal sealed class WaylandTextHistory
{
    private const int _capacity = 64;
    private readonly Entry[] _entries = new Entry[_capacity];
    private byte[]? _text;

    internal void Record(uint serial, in WaylandSurfaceText input)
    {
        int slot = (int)(serial & (_capacity - 1));
        var bytes = input.Text;
        if (!bytes.IsEmpty)
        {
            _text ??= new byte[_capacity * WaylandTextSnapshot.MaxBytes];
            bytes.CopyTo(_text.AsSpan(slot * WaylandTextSnapshot.MaxBytes, bytes.Length));
        }

        int unused = _entries[slot].Length - bytes.Length;
        if (unused > 0)
        {
            _text.AsSpan(slot * WaylandTextSnapshot.MaxBytes + bytes.Length, unused).Clear();
        }

        _entries[slot] = new(serial, true, input.State.Enabled, input.State.Revision,
            bytes.Length, input.CaretByte, input.AnchorByte);
    }

    internal bool TryRead(uint serial, uint beforeBytes, uint afterBytes, out int revision, out int before, out int after)
    {
        int slot = (int)(serial & (_capacity - 1));
        var entry = _entries[slot];
        revision = entry.Revision;
        before = 0;
        after = 0;
        int low = Math.Min(entry.Caret, entry.Anchor);
        int high = Math.Max(entry.Caret, entry.Anchor);
        if (!entry.Known || !entry.Enabled || entry.Serial != serial
            || beforeBytes > (uint)low || afterBytes > (uint)(entry.Length - high))
        {
            return false;
        }

        if (entry.Length == 0)
        {
            return true;
        }

        var text = _text.AsSpan(slot * WaylandTextSnapshot.MaxBytes, entry.Length);
        int start = low - (int)beforeBytes;
        int end = high + (int)afterBytes;
        if (SplitsScalar(text, start) || SplitsScalar(text, end))
        {
            return false;
        }

        before = Encoding.UTF8.GetCharCount(text[start..low]);
        after = Encoding.UTF8.GetCharCount(text[high..end]);
        return true;
    }

    internal void Clear()
    {
        Array.Clear(_entries);
        _text.AsSpan().Clear();
    }

    private static bool SplitsScalar(ReadOnlySpan<byte> text, int index) =>
        index < text.Length && (text[index] & 0xc0) == 0x80;

    private readonly record struct Entry(uint Serial, bool Known, bool Enabled, int Revision, int Length, int Caret, int Anchor);
}
