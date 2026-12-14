using System.Text;

namespace SoloUI.Platform.Wayland;

// Owns the last framework update while the surface waits for native keyboard focus.
internal struct WaylandSurfaceText
{
    private byte[]? _buffer;
    private int _length;

    internal TextInputState State { readonly get; private set; }

    internal bool HasSurrounding { readonly get; private set; }

    internal int CaretByte { readonly get; private set; }

    internal int AnchorByte { readonly get; private set; }

    internal readonly ReadOnlySpan<byte> Text => _buffer.AsSpan(0, _length);

    internal readonly ReadOnlySpan<byte> NullTerminatedText =>
        _length == 0 ? "\0"u8 : _buffer.AsSpan(0, _length + 1);

    internal void Set(in TextInputState state, ReadOnlySpan<char> text)
    {
        var snapshot = WaylandTextSnapshot.Create(state, text);
        int length = 0;
        if (!snapshot.Text.IsEmpty)
        {
            _buffer ??= new byte[WaylandTextSnapshot.MaxBytes + 1];
            length = Encoding.UTF8.GetBytes(snapshot.Text, _buffer);
        }

        if (length < _length)
        {
            _buffer.AsSpan(length, _length - length).Clear();
        }

        if (length > 0)
        {
            _buffer.AsSpan(length, 1).Clear();
        }

        _length = length;
        State = state with { SurroundingText = string.Empty };
        HasSurrounding = snapshot.HasSurrounding;
        CaretByte = snapshot.CaretByte;
        AnchorByte = snapshot.AnchorByte;
    }
}
