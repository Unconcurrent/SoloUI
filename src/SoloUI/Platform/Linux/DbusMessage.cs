using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe class DbusMessage(nint handle) : IDisposable
{
    private nint _handle = handle != 0 ? handle : throw new ArgumentException("A bus message needs a native handle.", nameof(handle));
    private long _nextWriterIdentity;

    internal long NextWriterIdentity() => ++_nextWriterIdentity;

    internal nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle == 0, this);
            return _handle;
        }
    }

    internal int Type => DbusNative.GetMessageType(Handle);

    internal uint ReplySerial => DbusNative.GetReplySerial(Handle);

    internal string? Sender => Marshal.PtrToStringUTF8(DbusNative.GetSender(Handle));

    internal string? Path => Marshal.PtrToStringUTF8(DbusNative.GetPath(Handle));

    internal string? Interface => Marshal.PtrToStringUTF8(DbusNative.GetInterface(Handle));

    internal string? Member => Marshal.PtrToStringUTF8(DbusNative.GetMember(Handle));

    internal static DbusMessage? CreateSignal(string path, string contract, string member) =>
        Adopt(DbusNative.NewSignal(path, contract, member));

    internal DbusMessage? CreateReply() => Adopt(DbusNative.NewMethodReturn(Handle));

    internal DbusMessage? CreateMethodError()
    {
        fixed (byte* error = "org.freedesktop.DBus.Error.UnknownMethod\0"u8)
        fixed (byte* detail = "Unknown desktop bus method or property.\0"u8)
        {
            return Adopt(DbusNative.NewError(Handle, error, detail));
        }
    }

    internal DbusMessage? CreateError(string name, string detail)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(detail);
        byte[] encodedName = System.Text.Encoding.UTF8.GetBytes(name + '\0');
        byte[] encodedDetail = System.Text.Encoding.UTF8.GetBytes(detail.Replace('\0', '\uFFFD') + '\0');
        fixed (byte* error = encodedName)
        fixed (byte* text = encodedDetail) { return Adopt(DbusNative.NewError(Handle, error, text)); }
    }

    private static DbusMessage? Adopt(nint handle) => handle == 0 ? null : new(handle);

    internal string? ErrorName => Marshal.PtrToStringUTF8(DbusNative.GetErrorName(Handle));

    internal Result<DbusMessage, PlatformException> Copy()
    {
        nint copy = DbusNative.CopyMessage(Handle);
        return copy != 0 ? new(new DbusMessage(copy))
            : new(new PlatformException("The desktop bus could not copy the queued method call."));
    }

    internal static Result<DbusMessage, PlatformException> CreateCall(ReadOnlySpan<byte> destination,
        ReadOnlySpan<byte> path, ReadOnlySpan<byte> @interface, ReadOnlySpan<byte> member)
    {
        ValidateCString(destination);
        ValidateCString(path);
        ValidateCString(@interface);
        ValidateCString(member);
        fixed (byte* target = destination)
        fixed (byte* objectPath = path)
        fixed (byte* contract = @interface)
        fixed (byte* method = member)
        {
            nint message = DbusNative.NewMethodCall(target, objectPath, contract, method);
            return message != 0 ? new(new DbusMessage(message))
                : new(new PlatformException("The desktop bus could not allocate a method call."));
        }
    }

    internal bool IsSignal(ReadOnlySpan<byte> @interface, ReadOnlySpan<byte> member)
    {
        ValidateCString(@interface);
        ValidateCString(member);
        fixed (byte* contract = @interface)
        fixed (byte* name = member)
        {
            return DbusNative.IsSignal(Handle, contract, name) != 0;
        }
    }

    internal DbusReader Read()
    {
        DbusIterator iterator = default;
        _ = DbusNative.InitializeIterator(Handle, &iterator);
        return new(this, iterator);
    }

    internal DbusWriter Append()
    {
        DbusIterator iterator = default;
        DbusNative.InitializeAppend(Handle, &iterator);
        return new(this, iterator);
    }

    public void Dispose()
    {
        nint message = _handle;
        _handle = 0;
        if (message != 0)
        {
            DbusNative.ReleaseMessage(message);
        }
    }

    internal static void ValidateCString(ReadOnlySpan<byte> value)
    {
        if (value.IsEmpty || value[^1] != 0 || value[..^1].Contains((byte)0))
        {
            throw new ArgumentException("A native bus name or signature needs exactly one terminating NUL.", nameof(value));
        }
    }
}
