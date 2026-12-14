using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// Borrows the message. Every native access checks that its owner remains alive.
[SupportedOSPlatform("linux")]
internal unsafe struct DbusReader(DbusMessage owner, DbusIterator iterator)
{
    private readonly DbusMessage _owner = owner;
    private DbusIterator _iterator = iterator;

    internal readonly int Type
    {
        get
        {
            _ = _owner.Handle;
            DbusIterator current = _iterator;
            return DbusNative.GetArgumentType(&current);
        }
    }

    internal bool TryString(out string value)
    {
        value = string.Empty;
        if (Type is not ('s' or 'o' or 'g'))
        {
            return false;
        }

        nint pointer = 0;
        DbusIterator current = _iterator;
        DbusNative.GetBasic(&current, &pointer);
        value = Marshal.PtrToStringUTF8(pointer) ?? string.Empty;
        Advance(ref current);
        return true;
    }

    internal bool TryUInt32(out uint value) => TryBasic('u', out value);

    internal bool TryInt32(out int value) => TryBasic('i', out value);
    internal bool TryInt64(out long value) => TryBasic('x', out value);

    internal bool TryDouble(out double value) => TryBasic('d', out value);

    internal bool TryBoolean(out bool value)
    {
        bool success = TryBasic('b', out int native);
        value = native != 0;
        return success;
    }

    internal bool TryContainer(out DbusReader child)
    {
        child = default;
        if (Type is not ('a' or 'v' or 'r' or 'e'))
        {
            return false;
        }

        DbusIterator current = _iterator;
        DbusIterator nested = default;
        DbusNative.Recurse(&current, &nested);
        child = new(_owner, nested);
        Advance(ref current);
        return true;
    }

    internal void Skip()
    {
        _ = _owner.Handle;
        DbusIterator current = _iterator;
        if (DbusNative.GetArgumentType(&current) != 0)
        {
            Advance(ref current);
        }
    }

    private bool TryBasic<T>(int type, out T value)
        where T : unmanaged
    {
        value = default;
        if (Type != type)
        {
            return false;
        }

        DbusIterator current = _iterator;
        T result = default;
        DbusNative.GetBasic(&current, &result);
        value = result;
        Advance(ref current);
        return true;
    }

    private void Advance(ref DbusIterator current)
    {
        fixed (DbusIterator* pointer = &current)
        {
            _ = DbusNative.Next(pointer);
        }

        _iterator = current;
    }
}
