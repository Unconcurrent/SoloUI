using System.Reflection;
using System.Runtime.InteropServices;

namespace QuickJS.Aot.Native;

/// <summary>Fixed 16-byte container for a QuickJS value, identical on 32- and 64-bit targets (see qjs_shim.h).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct QjsValue
{
    public ulong A;
    public ulong B;
}

/// <summary>
/// Blittable P/Invokes into libqjs (quickjs-ng + qjs_shim). No marshalling stubs, no delegates:
/// callbacks come in through function pointers installed once with <see cref="qjs_set_host_callbacks"/>.
/// </summary>
internal static unsafe class Qjs
{
    public const string Library = "qjs";

    static Qjs()
    {
        NativeLibrary.SetDllImportResolver(typeof(Qjs).Assembly, Resolve);
    }

    /// <summary>Forces the static constructor (resolver registration) before the first call.</summary>
    public static void EnsureLoaded()
    {
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library)
            return IntPtr.Zero;

        var baseDir = AppContext.BaseDirectory;
        var fileName = OperatingSystem.IsWindows() ? "qjs.dll" : OperatingSystem.IsMacOS() ? "libqjs.dylib" : "libqjs.so";
        foreach (var candidate in new[]
                 {
                     Path.Combine(baseDir, "native", RuntimeInformation.RuntimeIdentifier, fileName),
                     Path.Combine(baseDir, "native", GuessRid(), fileName),
                     Path.Combine(baseDir, fileName),
                     Path.Combine(baseDir, "runtimes", GuessRid(), "native", fileName),
                 })
        {
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
                return handle;
        }
        return NativeLibrary.TryLoad(fileName, assembly, searchPath, out var fallback) ? fallback : IntPtr.Zero;
    }

    private static string GuessRid()
    {
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            Architecture.Arm64 => "arm64",
            var other => other.ToString().ToLowerInvariant(),
        };
        return os + "-" + arch;
    }

    public const int TypeUndefined = 0, TypeNull = 1, TypeBool = 2, TypeInt = 3, TypeFloat = 4, TypeString = 5,
        TypeSymbol = 6, TypeObject = 7, TypeFunction = 8, TypeBigInt = 9, TypeException = 10, TypeOther = 11;

    public const int PropConfigurable = 1 << 0, PropWritable = 1 << 1, PropEnumerable = 1 << 2;
    public const int PropCWE = PropConfigurable | PropWritable | PropEnumerable;
    public const int EvalTypeGlobal = 0, EvalTypeModule = 1, EvalFlagStrict = 1 << 3, EvalFlagAsync = 1 << 7;
    [DllImport(Library)] public static extern byte* qjs_compile(IntPtr ctx, byte* source, nuint length, byte* fileName, int flags, out nuint bytecodeLength);
    [DllImport(Library)] public static extern void qjs_free_buffer(IntPtr ctx, void* buffer);
    [DllImport(Library)] public static extern int qjs_eval_bytecode(IntPtr ctx, byte* bytes, nuint length, QjsValue* output);

    [DllImport(Library)] public static extern void qjs_set_host_callbacks(
        delegate* unmanaged[Cdecl]<IntPtr, QjsValue*, int, QjsValue*, int, QjsValue*, void> call,
        delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, void> finalize,
        delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int> interrupt);
    [DllImport(Library)] public static extern byte* qjs_version();

    [DllImport(Library)] public static extern IntPtr qjs_runtime_new();
    [DllImport(Library)] public static extern void qjs_runtime_free(IntPtr rt);
    [DllImport(Library)] public static extern void qjs_runtime_set_opaque(IntPtr rt, IntPtr opaque);
    [DllImport(Library)] public static extern IntPtr qjs_runtime_get_opaque(IntPtr rt);
    [DllImport(Library)] public static extern void qjs_set_memory_limit(IntPtr rt, nuint limit);
    [DllImport(Library)] public static extern void qjs_set_max_stack_size(IntPtr rt, nuint size);
    [DllImport(Library)] public static extern void qjs_set_interrupt_handler(IntPtr rt, IntPtr opaque, int enabled);
    [DllImport(Library)] public static extern void qjs_update_stack_top(IntPtr rt);
    [DllImport(Library)] public static extern void qjs_run_gc(IntPtr rt);
    [DllImport(Library)] public static extern long qjs_memory_used(IntPtr rt);
    [DllImport(Library)] public static extern IntPtr qjs_context_new(IntPtr rt);
    [DllImport(Library)] public static extern void qjs_context_free(IntPtr ctx);
    [DllImport(Library)] public static extern IntPtr qjs_context_runtime(IntPtr ctx);
    [DllImport(Library)] public static extern void qjs_context_set_opaque(IntPtr ctx, IntPtr opaque);
    [DllImport(Library)] public static extern IntPtr qjs_context_get_opaque(IntPtr ctx);

    [DllImport(Library)] public static extern void qjs_free_value(IntPtr ctx, QjsValue* v);
    [DllImport(Library)] public static extern void qjs_free_value_rt(IntPtr rt, QjsValue* v);
    [DllImport(Library)] public static extern void qjs_dup_value(IntPtr ctx, QjsValue* v, QjsValue* output);

    [DllImport(Library)] public static extern void qjs_undefined(QjsValue* output);
    [DllImport(Library)] public static extern void qjs_null(QjsValue* output);
    [DllImport(Library)] public static extern void qjs_exception(QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_bool(int v, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_int32(int v, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_int64(IntPtr ctx, long v, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_float64(double v, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_bigint64(IntPtr ctx, long v, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_string_utf16(IntPtr ctx, char* chars, nuint len, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_string_utf8(IntPtr ctx, byte* utf8, nuint len, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_date(IntPtr ctx, double epochMs, QjsValue* output);

    [DllImport(Library)] public static extern int qjs_typeof(IntPtr ctx, QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_exception(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_array(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_date(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_error(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_promise(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_function(IntPtr ctx, QjsValue* v);
    [DllImport(Library)] public static extern int qjs_is_bytes(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_to_bool(IntPtr ctx, QjsValue* v);
    [DllImport(Library)] public static extern int qjs_to_int32(IntPtr ctx, QjsValue* v, int* output);
    [DllImport(Library)] public static extern int qjs_to_int64(IntPtr ctx, QjsValue* v, long* output);
    [DllImport(Library)] public static extern int qjs_to_float64(IntPtr ctx, QjsValue* v, double* output);
    [DllImport(Library)] public static extern int qjs_to_bigint64(IntPtr ctx, QjsValue* v, long* output);
    [DllImport(Library)] public static extern int qjs_get_int32(QjsValue* v);
    [DllImport(Library)] public static extern double qjs_get_float64(QjsValue* v);
    [DllImport(Library)] public static extern int qjs_get_bool(QjsValue* v);
    [DllImport(Library)] public static extern char* qjs_to_string_utf16(IntPtr ctx, QjsValue* v, nuint* len);
    [DllImport(Library)] public static extern void qjs_free_string_utf16(IntPtr ctx, char* s);
    [DllImport(Library)] public static extern int qjs_json_stringify(IntPtr ctx, QjsValue* v, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_json_parse(IntPtr ctx, char* json, nuint len, QjsValue* output);

    [DllImport(Library)] public static extern void qjs_new_object(IntPtr ctx, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_array(IntPtr ctx, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_get_global(IntPtr ctx, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_get_property(IntPtr ctx, QjsValue* obj, byte* name, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_set_property(IntPtr ctx, QjsValue* obj, byte* name, QjsValue* value);
    [DllImport(Library)] public static extern int qjs_define_value(IntPtr ctx, QjsValue* obj, byte* name, QjsValue* value, int flags);
    [DllImport(Library)] public static extern int qjs_define_getset(IntPtr ctx, QjsValue* obj, byte* name, QjsValue* getter, QjsValue* setter, int flags);
    [DllImport(Library)] public static extern int qjs_has_property(IntPtr ctx, QjsValue* obj, byte* name);
    [DllImport(Library)] public static extern int qjs_delete_property(IntPtr ctx, QjsValue* obj, byte* name);
    [DllImport(Library)] public static extern int qjs_get_index(IntPtr ctx, QjsValue* obj, uint index, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_set_index(IntPtr ctx, QjsValue* obj, uint index, QjsValue* value);
    [DllImport(Library)] public static extern int qjs_get_length(IntPtr ctx, QjsValue* obj, long* output);
    [DllImport(Library)] public static extern int qjs_object_keys(IntPtr ctx, QjsValue* obj, QjsValue* outArray);
    [DllImport(Library)] public static extern int qjs_instanceof(IntPtr ctx, QjsValue* v, QjsValue* ctor);
    [DllImport(Library)] public static extern int qjs_get_prototype(IntPtr ctx, QjsValue* v, QjsValue* output);

    [DllImport(Library)] public static extern void qjs_new_uint8array_copy(IntPtr ctx, byte* data, nuint len, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_arraybuffer_copy(IntPtr ctx, byte* data, nuint len, QjsValue* output);
    [DllImport(Library)] public static extern byte* qjs_get_bytes(IntPtr ctx, QjsValue* v, nuint* len);

    [DllImport(Library)] public static extern void qjs_new_function(IntPtr ctx, byte* name, int length, int magic, int isConstructor, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_call(IntPtr ctx, QjsValue* func, QjsValue* thisVal, int argc, QjsValue* argv, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_call_constructor(IntPtr ctx, QjsValue* func, int argc, QjsValue* argv, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_eval(IntPtr ctx, byte* utf8, nuint len, byte* filename, int flags, QjsValue* output);
    [DllImport(Library)] public static extern uint qjs_new_class(IntPtr rt, byte* name);
    [DllImport(Library)] public static extern void qjs_new_object_class(IntPtr ctx, uint classId, IntPtr opaque, QjsValue* output);
    [DllImport(Library)] public static extern void qjs_new_object_proto_class(IntPtr ctx, QjsValue* proto, uint classId, IntPtr opaque, QjsValue* output);
    [DllImport(Library)] public static extern uint qjs_get_class_id(QjsValue* v);
    [DllImport(Library)] public static extern IntPtr qjs_get_opaque(QjsValue* v, uint classId);
    [DllImport(Library)] public static extern void qjs_set_class_proto(IntPtr ctx, uint classId, QjsValue* proto);
    [DllImport(Library)] public static extern void qjs_get_class_proto(IntPtr ctx, uint classId, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_set_constructor(IntPtr ctx, QjsValue* func, QjsValue* proto);

    [DllImport(Library)] public static extern void qjs_throw_error(IntPtr ctx, char* message, nuint len, QjsValue* outException);
    [DllImport(Library)] public static extern void qjs_throw_type_error(IntPtr ctx, char* message, nuint len, QjsValue* outException);
    [DllImport(Library)] public static extern void qjs_throw(IntPtr ctx, QjsValue* error, QjsValue* outException);
    [DllImport(Library)] public static extern void qjs_get_exception(IntPtr ctx, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_has_exception(IntPtr ctx);

    [DllImport(Library)] public static extern void qjs_new_promise(IntPtr ctx, QjsValue* outPromise, QjsValue* outResolve, QjsValue* outReject);
    [DllImport(Library)] public static extern int qjs_promise_state(IntPtr ctx, QjsValue* promise);
    [DllImport(Library)] public static extern void qjs_promise_result(IntPtr ctx, QjsValue* promise, QjsValue* output);
    [DllImport(Library)] public static extern int qjs_is_job_pending(IntPtr rt);
    [DllImport(Library)] public static extern int qjs_execute_pending_job(IntPtr rt, IntPtr* ctxOut);
}
