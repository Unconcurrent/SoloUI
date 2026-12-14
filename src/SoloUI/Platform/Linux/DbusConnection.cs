using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// A single private client bus, never shared with another library's handlers.
[SupportedOSPlatform("linux")]
internal sealed unsafe class DbusConnection : IDisposable
{
    private nint _handle;

    private DbusConnection(nint handle, string uniqueName)
    {
        _handle = handle;
        UniqueName = uniqueName;
    }

    internal string UniqueName { get; private set; }

    internal bool SetUniqueName(string name)
    {
        if (UniqueName.Length != 0 || name.Length < 2 || name[0] != ':' || name.Contains('\0', StringComparison.Ordinal))
        { return false; }
        UniqueName = name;
        return true;
    }

    internal static Result<DbusConnection, PlatformException> OpenAddress(string address)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        if (address.Contains('\0', StringComparison.Ordinal)) { throw new ArgumentException("Invalid bus address.", nameof(address)); }
        DbusError error = default;
        DbusNative.InitializeError(&error);
        try
        {
            nint handle = DbusNative.OpenPrivate(address, &error);
            if (handle == 0)
            {
                return new(new PlatformException("The accessibility bus could not be opened: " +
                    (Marshal.PtrToStringUTF8(error.Message) ?? "No native error detail was supplied.")));
            }
            DbusNative.SetExitOnDisconnect(handle, 0);
            return new(new DbusConnection(handle, string.Empty));
        }
        finally { DbusNative.FreeError(&error); }
    }

    internal bool IsDisposed => _handle == 0;

    internal nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle == 0, this);
            return _handle;
        }
    }

    internal bool IsConnected => _handle != 0 && DbusNative.IsConnected(_handle) != 0;

    internal static Result<DbusConnection, PlatformException> CreateSession()
    {
        // Do not let libdbus autolaunch a new session bus when this desktop has
        // supplied none. Backend services belong to the existing user session.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
        {
            return new(new PlatformException("This desktop has no existing session D-Bus address."));
        }

        DbusError error = default;
        bool initialized = false;
        nint connection = 0;
        bool transferred = false;
        try
        {
            DbusNative.InitializeError(&error);
            initialized = true;
            connection = DbusNative.GetPrivateBus(0, &error);
            if (connection == 0)
            {
                string detail = Marshal.PtrToStringUTF8(error.Message) ?? "No native error detail was supplied.";
                return new(new PlatformException("The desktop session bus could not be opened: " + detail));
            }

            DbusNative.SetExitOnDisconnect(connection, 0);
            string? name = Marshal.PtrToStringUTF8(DbusNative.GetUniqueName(connection));
            if (name is null)
            {
                return new(new PlatformException("The desktop session bus did not register a client identity."));
            }

            var owner = new DbusConnection(connection, name);
            transferred = true;
            return new(owner);
        }
        catch (DllNotFoundException errorException)
        {
            return new(new PlatformException("The native desktop D-Bus library is unavailable.", errorException));
        }
        catch (EntryPointNotFoundException errorException)
        {
            return new(new PlatformException("The native desktop D-Bus API is unavailable.", errorException));
        }
        finally
        {
            if (initialized)
            {
                DbusNative.FreeError(&error);
            }

            if (!transferred && connection != 0)
            {
                DbusNative.CloseConnection(connection);
                DbusNative.ReleaseConnection(connection);
            }
        }
    }

    internal Result<uint, PlatformException> Send(DbusMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        uint serial = 0;
        return DbusNative.Send(Handle, message.Handle, &serial) != 0 ? new(serial)
            : new(new PlatformException("The desktop bus could not queue the method call."));
    }

    internal DbusMessage? Pop()
    {
        nint message = DbusNative.PopMessage(Handle);
        return message == 0 ? null : new DbusMessage(message);
    }

    public void Dispose()
    {
        // The composed bus owner first unregisters watches and timeouts while
        // their callback contexts are alive, then disposes this connection.
        nint connection = _handle;
        _handle = 0;
        if (connection != 0)
        {
            DbusNative.CloseConnection(connection);
            DbusNative.ReleaseConnection(connection);
        }
    }
}
