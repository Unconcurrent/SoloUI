using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

[StructLayout(LayoutKind.Sequential)]
internal struct DbusError
{
    internal nint Name;
    internal nint Message;
    internal uint Bits;
    internal nint Padding;
}

// The public header's opaque iterator layout, including its reserved fields.
[StructLayout(LayoutKind.Sequential)]
internal struct DbusIterator
{
    internal nint Dummy1;
    internal nint Dummy2;
    internal uint Dummy3;
    internal int Dummy4;
    internal int Dummy5;
    internal int Dummy6;
    internal int Dummy7;
    internal int Dummy8;
    internal int Dummy9;
    internal int Dummy10;
    internal int Dummy11;
    internal int Padding1;
    internal nint Padding2;
    internal nint Padding3;
}

internal static unsafe partial class DbusNative
{
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_copy")]
    internal static partial nint CopyMessage(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_error_init")]
    internal static partial void InitializeError(DbusError* error);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_error_free")]
    internal static partial void FreeError(DbusError* error);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_bus_get_private")]
    internal static partial nint GetPrivateBus(int type, DbusError* error);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_open_private", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint OpenPrivate(string address, DbusError* error);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_bus_get_unique_name")]
    internal static partial nint GetUniqueName(nint connection);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_set_exit_on_disconnect")]
    internal static partial void SetExitOnDisconnect(nint connection, int enabled);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_get_is_connected")]
    internal static partial int IsConnected(nint connection);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_close")]
    internal static partial void CloseConnection(nint connection);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_unref")]
    internal static partial void ReleaseConnection(nint connection);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_send")]
    internal static partial int Send(nint connection, nint message, uint* serial);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_pop_message")]
    internal static partial nint PopMessage(nint connection);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_method_call")]
    internal static partial nint NewMethodCall(byte* destination, byte* path, byte* @interface, byte* member);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_method_return")]
    internal static partial nint NewMethodReturn(nint request);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_error")]
    internal static partial nint NewError(nint request, byte* name, byte* text);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_signal",
        StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint NewSignal(string path, string contract, string member);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_interface")]
    internal static partial nint GetInterface(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_member")]
    internal static partial nint GetMember(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_append_fixed_array")]
    internal static partial int AppendFixedArray(DbusIterator* iterator, int type, void* value, int length);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_unref")]
    internal static partial void ReleaseMessage(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_type")]
    internal static partial int GetMessageType(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_reply_serial")]
    internal static partial uint GetReplySerial(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_path")]
    internal static partial nint GetPath(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_sender")]
    internal static partial nint GetSender(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_error_name")]
    internal static partial nint GetErrorName(nint message);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_is_signal")]
    internal static partial int IsSignal(nint message, byte* @interface, byte* member);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_init")]
    internal static partial int InitializeIterator(nint message, DbusIterator* iterator);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_init_append")]
    internal static partial void InitializeAppend(nint message, DbusIterator* iterator);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_next")]
    internal static partial int Next(DbusIterator* iterator);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_get_arg_type")]
    internal static partial int GetArgumentType(DbusIterator* iterator);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_get_basic")]
    internal static partial void GetBasic(DbusIterator* iterator, void* value);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_recurse")]
    internal static partial void Recurse(DbusIterator* iterator, DbusIterator* child);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_append_basic")]
    internal static partial int AppendBasic(DbusIterator* iterator, int type, void* value);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_open_container")]
    internal static partial int OpenContainer(DbusIterator* iterator, int type, byte* signature, DbusIterator* child);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_close_container")]
    internal static partial int CloseContainer(DbusIterator* iterator, DbusIterator* child);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_abandon_container")]
    internal static partial void AbandonContainer(DbusIterator* iterator, DbusIterator* child);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_set_watch_functions")]
    internal static partial int SetWatchFunctions(nint connection,
        delegate* unmanaged[Cdecl]<nint, nint, int> add,
        delegate* unmanaged[Cdecl]<nint, nint, void> remove,
        delegate* unmanaged[Cdecl]<nint, nint, void> toggle, nint data, nint freeData);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_set_timeout_functions")]
    internal static partial int SetTimeoutFunctions(nint connection,
        delegate* unmanaged[Cdecl]<nint, nint, int> add,
        delegate* unmanaged[Cdecl]<nint, nint, void> remove,
        delegate* unmanaged[Cdecl]<nint, nint, void> toggle, nint data, nint freeData);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_watch_get_unix_fd")]
    internal static partial int GetWatchDescriptor(nint watch);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_watch_get_flags")]
    internal static partial uint GetWatchFlags(nint watch);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_watch_get_enabled")]
    internal static partial int IsWatchEnabled(nint watch);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_watch_handle")]
    internal static partial int HandleWatch(nint watch, uint flags);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_timeout_get_interval")]
    internal static partial int GetTimeoutInterval(nint timeout);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_timeout_get_enabled")]
    internal static partial int IsTimeoutEnabled(nint timeout);

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_timeout_handle")]
    internal static partial int HandleTimeout(nint timeout);
}
