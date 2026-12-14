using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

// Root and nested iterators are borrowed. Every successful Open must be matched
// by Close or Abandon on its parent before sending or disposing the message.
[SupportedOSPlatform("linux")]
internal unsafe struct DbusWriter(DbusMessage owner, DbusIterator iterator)
{
    private DbusMessage? _owner = owner;
    private DbusIterator _iterator = iterator;
    private readonly long _identity = owner.NextWriterIdentity();
    private long _parentIdentity;

    internal bool IsOpen { get; private set; }

    internal bool String(string value) => WriteString('s', value);

    internal bool ObjectPath(string value) => WriteString('o', value);

    private bool WriteString(int type, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A desktop bus string cannot contain NUL.", nameof(value));
        }

        byte[] bytes = Encoding.UTF8.GetBytes(value + '\0');
        fixed (byte* pointer = bytes)
        {
            nint address = (nint)pointer;
            return Basic(type, address);
        }
    }

    internal bool Bytes(ReadOnlySpan<byte> value)
    {
        if (!Open('a', "y\0"u8, out var array)) { return false; }
        try
        {
            fixed (byte* pointer = value)
            {
                var address = pointer;
                var cursor = array._iterator;
                int appended = DbusNative.AppendFixedArray(&cursor, 'y', &address, value.Length);
                array._iterator = cursor;
                return appended != 0 && Close(ref array);
            }
        }
        finally { if (array.IsOpen) { Abandon(ref array); } }
    }

    internal bool UnixDescriptor(int descriptor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(descriptor);
        return Basic('h', descriptor);
    }

    internal bool UInt32(uint value) => Basic('u', value);

    internal bool Byte(byte value) => Basic('y', value);

    internal bool Int32(int value) => Basic('i', value);
    internal bool Int64(long value) => Basic('x', value);

    internal bool Double(double value) => Basic('d', value);

    internal bool Boolean(bool value) => Basic('b', value ? 1 : 0);

    internal bool Open(int type, ReadOnlySpan<byte> signature, out DbusWriter child)
    {
        child = default;
        if (type is not ('a' or 'v' or 'r' or 'e'))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        if (type is 'a' or 'v')
        {
            DbusMessage.ValidateCString(signature);
        }
        else if (!signature.IsEmpty)
        {
            throw new ArgumentException("A struct or dictionary-entry signature is inferred from its contents.", nameof(signature));
        }

        DbusMessage message = Owner();
        DbusIterator current = _iterator;
        DbusIterator nested = default;
        bool opened;
        fixed (byte* bytes = signature)
        {
            opened = DbusNative.OpenContainer(&current, type, bytes, &nested) != 0;
        }

        _iterator = current;
        if (!opened)
        {
            return false;
        }

        child = new(message, nested) { IsOpen = true, _parentIdentity = _identity };
        return true;
    }

    internal bool Close(ref DbusWriter child)
    {
        ValidateChild(child);
        DbusIterator current = _iterator;
        DbusIterator nested = child._iterator;
        // libdbus closes and invalidates the child even when close reports OOM.
        // A caller must never abandon that already-closed child during cleanup.
        bool closed = DbusNative.CloseContainer(&current, &nested) != 0;
        _iterator = current;
        child._owner = null;
        child.IsOpen = false;
        return closed;
    }

    internal void Abandon(ref DbusWriter child)
    {
        ValidateChild(child);
        DbusIterator current = _iterator;
        DbusIterator nested = child._iterator;
        DbusNative.AbandonContainer(&current, &nested);
        _iterator = current;
        child._owner = null;
        child.IsOpen = false;
    }

    private bool Basic<T>(int type, T value)
        where T : unmanaged
    {
        _ = Owner();
        DbusIterator current = _iterator;
        bool appended = DbusNative.AppendBasic(&current, type, &value) != 0;
        _iterator = current;
        return appended;
    }

    private readonly DbusMessage Owner()
    {
        DbusMessage owner = _owner ?? throw new InvalidOperationException("The bus writer is not open.");
        _ = owner.Handle;
        return owner;
    }

    private readonly void ValidateChild(in DbusWriter child)
    {
        if (!ReferenceEquals(Owner(), child.Owner()) || !child.IsOpen || child._parentIdentity != _identity)
        {
            throw new ArgumentException("The writer does not own this open container.", nameof(child));
        }
    }
}
