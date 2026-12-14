using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static unsafe partial class WpeGObject
{
    private const string _object = "libgobject-2.0.so.0";
    private const string _glib = "libglib-2.0.so.0";
    private const string _io = "libgio-2.0.so.0";

    // These are the public GTypeQuery, GValue and GError records. GValue uses two guint64-sized union slots.
    internal struct TypeQuery
    {
        internal nuint Type;
        internal nint Name;
        internal uint ClassSize;
        internal uint InstanceSize;
    }

    internal struct Value
    {
        internal nuint Type;
        internal ulong First;
        internal ulong Second;
    }

    internal struct Error
    {
        internal uint Domain;
        internal int Code;
        internal nint Message;
    }

    internal static string? Text(nint text) => Marshal.PtrToStringUTF8(text);

    internal static string? TakeError(nint error)
    {
        if (error == 0) { return null; }
        try { return Text(((Error*)error)->Message); }
        finally { FreeError(error); }
    }

    [LibraryImport(_object, EntryPoint = "g_object_new_with_properties")]
    internal static partial nint New(nuint type, uint count, nint* names, Value* values);

    [LibraryImport(_object, EntryPoint = "g_value_init")]
    internal static partial nint InitValue(Value* value, nuint type);

    [LibraryImport(_object, EntryPoint = "g_value_set_object")]
    internal static partial void SetObject(Value* value, nint instance);

    [LibraryImport(_object, EntryPoint = "g_value_unset")]
    internal static partial void UnsetValue(Value* value);

    [LibraryImport(_object, EntryPoint = "g_object_ref")]
    internal static partial nint Ref(nint instance);

    [LibraryImport(_object, EntryPoint = "g_object_unref")]
    internal static partial void Unref(nint instance);

    [LibraryImport(_object, EntryPoint = "g_signal_connect_data", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nuint Connect(nint instance, string signal, nint handler, nint data, nint destroyData, int flags);

    [LibraryImport(_object, EntryPoint = "g_signal_handler_disconnect")]
    internal static partial void Disconnect(nint instance, nuint handler);

    [LibraryImport(_object, EntryPoint = "g_type_query")]
    internal static partial void QueryType(nuint type, out TypeQuery query);

    [LibraryImport(_object, EntryPoint = "g_type_from_name", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nuint TypeFromName(string name);

    [LibraryImport(_object, EntryPoint = "g_type_register_static_simple", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nuint RegisterType(nuint parent, string name, uint classSize, nint init, uint instanceSize,
        nint initializeInstance, uint flags);

    [LibraryImport(_object, EntryPoint = "g_type_check_instance_is_a")]
    internal static partial int IsType(nint instance, nuint type);

    [LibraryImport(_object, EntryPoint = "g_object_set_data", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetData(nint instance, string key, nint data);

    [LibraryImport(_object, EntryPoint = "g_object_get_data", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetData(nint instance, string key);

    [LibraryImport(_object, EntryPoint = "g_signal_emit_by_name", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void Emit(nint instance, string signal);

    [LibraryImport(_object, EntryPoint = "g_signal_emit_by_name", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void EmitText(nint instance, string signal, string text);

    [LibraryImport(_object, EntryPoint = "g_signal_emit_by_name", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void EmitDelete(nint instance, string signal, int offset, uint count);

    [LibraryImport(_glib, EntryPoint = "g_bytes_get_data")]
    internal static partial byte* BytesData(nint bytes, out nuint length);

    [LibraryImport(_glib, EntryPoint = "g_error_free")]
    private static partial void FreeError(nint error);

    [LibraryImport(_glib, EntryPoint = "g_free")]
    internal static partial void Free(nint allocation);

    [LibraryImport(_glib, EntryPoint = "g_strdup", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Duplicate(string value);

    [LibraryImport(_glib, EntryPoint = "g_get_monotonic_time")]
    internal static partial long MonotonicMicroseconds();

    [LibraryImport(_glib, EntryPoint = "g_timeout_add_full")]
    internal static partial uint ScheduleTimeout(int priority, uint milliseconds, nint function, nint data, nint notify);

    [LibraryImport(_glib, EntryPoint = "g_source_remove")]
    internal static partial int RemoveSource(uint source);

    internal static nint NewWithDisplay(nuint type, nint display)
    {
        const nuint objectType = 20 << 2;
        Value property = default;
        _ = InitValue(&property, objectType);
        try
        {
            SetObject(&property, display);
            fixed (byte* propertyName = "display\0"u8)
            {
                nint name = (nint)propertyName;
                return New(type, 1, &name, &property);
            }
        }
        finally { UnsetValue(&property); }
    }

    [LibraryImport(_io, EntryPoint = "g_cancellable_new")]
    internal static partial nint NewCancellation();

    [LibraryImport(_io, EntryPoint = "g_cancellable_cancel")]
    internal static partial void Cancel(nint cancellable);
}
