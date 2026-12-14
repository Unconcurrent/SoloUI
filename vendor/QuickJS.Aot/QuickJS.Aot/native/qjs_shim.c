#include "qjs_shim.h"
#include "quickjs.h"

#include <stdlib.h>
#include <string.h>

/* ---- value container ---------------------------------------------------- */

static inline JSValue Q2J(const qjs_value *v)
{
    JSValue j;
    memcpy(&j, v, sizeof(JSValue));
    return j;
}

static inline void J2Q(JSValue j, qjs_value *out)
{
    memset(out, 0, sizeof(*out));
    memcpy(out, &j, sizeof(JSValue));
}

/* ---- host callbacks ------------------------------------------------------ */

static qjs_host_call_fn host_call;
static qjs_host_finalize_fn host_finalize;
static qjs_host_interrupt_fn host_interrupt;

void qjs_set_host_callbacks(qjs_host_call_fn call, qjs_host_finalize_fn finalize, qjs_host_interrupt_fn interrupt)
{
    host_call = call;
    host_finalize = finalize;
    host_interrupt = interrupt;
}

const char *qjs_version(void) { return JS_GetVersion(); }

static JSValue trampoline(JSContext *ctx, JSValueConst this_val, int argc, JSValueConst *argv, int magic)
{
    qjs_value stack_args[8];
    qjs_value *args = stack_args;
    qjs_value self, result;

    if (!host_call)
        return JS_ThrowInternalError(ctx, "qjs host callbacks not installed");

    if (argc > 8) {
        args = (qjs_value *)malloc((size_t)argc * sizeof(qjs_value));
        if (!args)
            return JS_ThrowOutOfMemory(ctx);
    }
    for (int i = 0; i < argc; i++)
        J2Q(argv[i], &args[i]);
    J2Q(this_val, &self);
    J2Q(JS_UNDEFINED, &result);

    host_call(ctx, &self, argc, args, magic, &result);

    if (args != stack_args)
        free(args);
    return Q2J(&result);
}

typedef struct host_closure_data {
    JSRuntime *rt;
    int magic;
    int constructing;
} host_closure_data;

typedef struct host_runtime_data {
    void *managed;
    JSClassID constructor_class;
} host_runtime_data;

static JSValue closure_trampoline(JSContext *ctx, JSValueConst this_val, int argc,
                                  JSValueConst *argv, int ignored_magic, void *opaque)
{
    host_closure_data *data = (host_closure_data *)opaque;
    (void)ignored_magic;
    return trampoline(ctx, this_val, argc, argv, data->magic);
}

static void closure_finalizer(void *opaque)
{
    host_closure_data *data = (host_closure_data *)opaque;
    if (host_finalize)
        host_finalize(data->rt, 0, (void *)(intptr_t)(data->magic + 1));
    /* JS_NewCClosure can fail either before or after taking opaque ownership. */
    if (!data->constructing)
        free(data);
}

static void constructor_finalizer(JSRuntime *rt, JSValueConst value)
{
    host_closure_data *data = JS_GetOpaque(value, JS_GetClassID(value));
    if (data) closure_finalizer(data);
}

static JSValue constructor_call(JSContext *ctx, JSValueConst function, JSValueConst new_target,
                                int argc, JSValueConst *argv, int flags)
{
    if (!(flags & JS_CALL_FLAG_CONSTRUCTOR))
        return JS_ThrowTypeError(ctx, "constructor requires new");
    host_closure_data *data = JS_GetOpaque(function, JS_GetClassID(function));
    return trampoline(ctx, new_target, argc, argv, data->magic);
}

static void class_finalizer(JSRuntime *rt, JSValueConst val)
{
    JSClassID id = JS_GetClassID(val);
    void *opaque = JS_GetOpaque(val, id);
    if (host_finalize)
        host_finalize(rt, id, opaque);
}

static int interrupt_trampoline(JSRuntime *rt, void *opaque)
{
    return host_interrupt ? host_interrupt(rt, opaque) : 0;
}

/* ---- runtime / context --------------------------------------------------- */

JSRuntime *qjs_runtime_new(void)
{
    JSRuntime *rt = JS_NewRuntime();
    if (!rt) return NULL;
    host_runtime_data *data = calloc(1, sizeof(*data));
    if (!data) { JS_FreeRuntime(rt); return NULL; }
    JSClassDef definition = { .class_name = "Function", .finalizer = constructor_finalizer,
                              .call = constructor_call };
    JS_NewClassID(rt, &data->constructor_class);
    if (JS_NewClass(rt, data->constructor_class, &definition) < 0) {
        free(data);
        JS_FreeRuntime(rt);
        return NULL;
    }
    JS_SetRuntimeOpaque(rt, data);
    return rt;
}
void qjs_runtime_free(JSRuntime *rt)
{
    void *data = JS_GetRuntimeOpaque(rt);
    JS_FreeRuntime(rt);
    free(data);
}
void qjs_runtime_set_opaque(JSRuntime *rt, void *opaque) { ((host_runtime_data *)JS_GetRuntimeOpaque(rt))->managed = opaque; }
void *qjs_runtime_get_opaque(JSRuntime *rt) { return ((host_runtime_data *)JS_GetRuntimeOpaque(rt))->managed; }
void qjs_set_memory_limit(JSRuntime *rt, size_t limit) { JS_SetMemoryLimit(rt, limit); }
void qjs_set_max_stack_size(JSRuntime *rt, size_t size) { JS_SetMaxStackSize(rt, size); }
void qjs_update_stack_top(JSRuntime *rt) { JS_UpdateStackTop(rt); }
void qjs_run_gc(JSRuntime *rt) { JS_RunGC(rt); }
int64_t qjs_memory_used(JSRuntime *rt)
{
    JSMemoryUsage usage;
    JS_ComputeMemoryUsage(rt, &usage);
    return usage.memory_used_size;
}

void qjs_set_interrupt_handler(JSRuntime *rt, void *opaque, int enabled)
{
    JS_SetInterruptHandler(rt, enabled ? interrupt_trampoline : NULL, opaque);
}

JSContext *qjs_context_new(JSRuntime *rt) { return JS_NewContext(rt); }
void qjs_context_free(JSContext *ctx) { JS_FreeContext(ctx); }
JSRuntime *qjs_context_runtime(JSContext *ctx) { return JS_GetRuntime(ctx); }
void qjs_context_set_opaque(JSContext *ctx, void *opaque) { JS_SetContextOpaque(ctx, opaque); }
void *qjs_context_get_opaque(JSContext *ctx) { return JS_GetContextOpaque(ctx); }

/* ---- lifetime ------------------------------------------------------------ */

void qjs_free_value(JSContext *ctx, const qjs_value *v) { JS_FreeValue(ctx, Q2J(v)); }
void qjs_free_value_rt(JSRuntime *rt, const qjs_value *v) { JS_FreeValueRT(rt, Q2J(v)); }
void qjs_dup_value(JSContext *ctx, const qjs_value *v, qjs_value *out) { J2Q(JS_DupValue(ctx, Q2J(v)), out); }

/* ---- primitives ---------------------------------------------------------- */

void qjs_undefined(qjs_value *out) { J2Q(JS_UNDEFINED, out); }
void qjs_null(qjs_value *out) { J2Q(JS_NULL, out); }
void qjs_exception(qjs_value *out) { J2Q(JS_EXCEPTION, out); }
void qjs_new_bool(int v, qjs_value *out) { J2Q(JS_NewBool(NULL, v != 0), out); }
void qjs_new_int32(int32_t v, qjs_value *out) { J2Q(JS_NewInt32(NULL, v), out); }
void qjs_new_int64(JSContext *ctx, int64_t v, qjs_value *out) { J2Q(JS_NewInt64(ctx, v), out); }
void qjs_new_float64(double v, qjs_value *out) { J2Q(JS_NewFloat64(NULL, v), out); }
void qjs_new_bigint64(JSContext *ctx, int64_t v, qjs_value *out) { J2Q(JS_NewBigInt64(ctx, v), out); }
void qjs_new_string_utf16(JSContext *ctx, const uint16_t *chars, size_t len, qjs_value *out) { J2Q(JS_NewStringUTF16(ctx, chars, len), out); }
void qjs_new_string_utf8(JSContext *ctx, const char *utf8, size_t len, qjs_value *out) { J2Q(JS_NewStringLen(ctx, utf8, len), out); }
void qjs_new_date(JSContext *ctx, double epoch_ms, qjs_value *out) { J2Q(JS_NewDate(ctx, epoch_ms), out); }

/* ---- inspection ---------------------------------------------------------- */

int qjs_typeof(JSContext *ctx, const qjs_value *v)
{
    JSValue j = Q2J(v);
    switch (JS_VALUE_GET_TAG(j)) {
    case JS_TAG_UNDEFINED: return QJS_TYPE_UNDEFINED;
    case JS_TAG_NULL: return QJS_TYPE_NULL;
    case JS_TAG_BOOL: return QJS_TYPE_BOOL;
    case JS_TAG_INT: return QJS_TYPE_INT;
    case JS_TAG_STRING:
    case JS_TAG_STRING_ROPE: return QJS_TYPE_STRING;
    case JS_TAG_SYMBOL: return QJS_TYPE_SYMBOL;
    case JS_TAG_BIG_INT:
    case JS_TAG_SHORT_BIG_INT: return QJS_TYPE_BIGINT;
    case JS_TAG_EXCEPTION: return QJS_TYPE_EXCEPTION;
    case JS_TAG_OBJECT: return JS_IsFunction(ctx, j) ? QJS_TYPE_FUNCTION : QJS_TYPE_OBJECT;
    default:
        if (JS_TAG_IS_FLOAT64(JS_VALUE_GET_TAG(j)))
            return QJS_TYPE_FLOAT;
        return QJS_TYPE_OTHER;
    }
}

int qjs_is_exception(const qjs_value *v) { return JS_IsException(Q2J(v)); }
int qjs_is_array(const qjs_value *v) { return JS_IsArray(Q2J(v)); }
int qjs_is_date(const qjs_value *v) { return JS_IsDate(Q2J(v)); }
int qjs_is_error(const qjs_value *v) { return JS_IsError(Q2J(v)); }
int qjs_is_promise(const qjs_value *v) { return JS_IsPromise(Q2J(v)); }
int qjs_is_function(JSContext *ctx, const qjs_value *v) { return JS_IsFunction(ctx, Q2J(v)); }
int qjs_is_bytes(const qjs_value *v)
{
    JSValue j = Q2J(v);
    return JS_IsArrayBuffer(j) || JS_GetTypedArrayType(j) >= 0;
}

int qjs_to_bool(JSContext *ctx, const qjs_value *v) { return JS_ToBool(ctx, Q2J(v)); }
int qjs_to_int32(JSContext *ctx, const qjs_value *v, int32_t *out) { return JS_ToInt32(ctx, out, Q2J(v)); }
int qjs_to_int64(JSContext *ctx, const qjs_value *v, int64_t *out) { return JS_ToInt64(ctx, out, Q2J(v)); }
int qjs_to_float64(JSContext *ctx, const qjs_value *v, double *out) { return JS_ToFloat64(ctx, out, Q2J(v)); }
int qjs_to_bigint64(JSContext *ctx, const qjs_value *v, int64_t *out) { return JS_ToBigInt64(ctx, out, Q2J(v)); }
int qjs_get_int32(const qjs_value *v) { return JS_VALUE_GET_INT(Q2J(v)); }
double qjs_get_float64(const qjs_value *v) { return JS_VALUE_GET_FLOAT64(Q2J(v)); }
int qjs_get_bool(const qjs_value *v) { return JS_VALUE_GET_BOOL(Q2J(v)); }

const uint16_t *qjs_to_string_utf16(JSContext *ctx, const qjs_value *v, size_t *len)
{
    return JS_ToCStringLenUTF16(ctx, len, Q2J(v));
}

void qjs_free_string_utf16(JSContext *ctx, const uint16_t *s) { JS_FreeCStringUTF16(ctx, s); }

int qjs_json_stringify(JSContext *ctx, const qjs_value *v, qjs_value *out)
{
    JSValue r = JS_JSONStringify(ctx, Q2J(v), JS_UNDEFINED, JS_UNDEFINED);
    J2Q(r, out);
    return JS_IsException(r) ? -1 : 0;
}

int qjs_json_parse(JSContext *ctx, const uint16_t *json, size_t len, qjs_value *out)
{
    /* JS_ParseJSON wants UTF-8: go through a JS string and JSON.parse to avoid a hand-written transcoder. */
    JSValue text = JS_NewStringUTF16(ctx, json, len);
    if (JS_IsException(text)) {
        J2Q(text, out);
        return -1;
    }
    JSValue global = JS_GetGlobalObject(ctx);
    JSValue json_obj = JS_GetPropertyStr(ctx, global, "JSON");
    JSValue parse = JS_GetPropertyStr(ctx, json_obj, "parse");
    JSValue r = JS_Call(ctx, parse, json_obj, 1, &text);
    JS_FreeValue(ctx, parse);
    JS_FreeValue(ctx, json_obj);
    JS_FreeValue(ctx, global);
    JS_FreeValue(ctx, text);
    J2Q(r, out);
    return JS_IsException(r) ? -1 : 0;
}

/* ---- objects ------------------------------------------------------------- */

void qjs_new_object(JSContext *ctx, qjs_value *out) { J2Q(JS_NewObject(ctx), out); }
void qjs_new_array(JSContext *ctx, qjs_value *out) { J2Q(JS_NewArray(ctx), out); }
void qjs_get_global(JSContext *ctx, qjs_value *out) { J2Q(JS_GetGlobalObject(ctx), out); }

int qjs_get_property(JSContext *ctx, const qjs_value *obj, const char *name, qjs_value *out)
{
    JSValue r = JS_GetPropertyStr(ctx, Q2J(obj), name);
    J2Q(r, out);
    return JS_IsException(r) ? -1 : 0;
}

int qjs_set_property(JSContext *ctx, const qjs_value *obj, const char *name, const qjs_value *value)
{
    return JS_SetPropertyStr(ctx, Q2J(obj), name, Q2J(value));
}

int qjs_define_value(JSContext *ctx, const qjs_value *obj, const char *name, const qjs_value *value, int flags)
{
    return JS_DefinePropertyValueStr(ctx, Q2J(obj), name, Q2J(value), flags);
}

int qjs_define_getset(JSContext *ctx, const qjs_value *obj, const char *name, const qjs_value *getter, const qjs_value *setter, int flags)
{
    JSAtom atom = JS_NewAtom(ctx, name);
    int r = JS_DefinePropertyGetSet(ctx, Q2J(obj), atom, Q2J(getter), Q2J(setter), flags);
    JS_FreeAtom(ctx, atom);
    return r;
}

int qjs_has_property(JSContext *ctx, const qjs_value *obj, const char *name)
{
    JSAtom atom = JS_NewAtom(ctx, name);
    int r = JS_HasProperty(ctx, Q2J(obj), atom);
    JS_FreeAtom(ctx, atom);
    return r;
}

int qjs_delete_property(JSContext *ctx, const qjs_value *obj, const char *name)
{
    JSAtom atom = JS_NewAtom(ctx, name);
    int r = JS_DeleteProperty(ctx, Q2J(obj), atom, 0);
    JS_FreeAtom(ctx, atom);
    return r;
}

int qjs_get_index(JSContext *ctx, const qjs_value *obj, uint32_t index, qjs_value *out)
{
    JSValue r = JS_GetPropertyUint32(ctx, Q2J(obj), index);
    J2Q(r, out);
    return JS_IsException(r) ? -1 : 0;
}

int qjs_set_index(JSContext *ctx, const qjs_value *obj, uint32_t index, const qjs_value *value)
{
    return JS_SetPropertyUint32(ctx, Q2J(obj), index, Q2J(value));
}

int qjs_get_length(JSContext *ctx, const qjs_value *obj, int64_t *out) { return JS_GetLength(ctx, Q2J(obj), out); }

int qjs_object_keys(JSContext *ctx, const qjs_value *obj, qjs_value *out_array)
{
    JSPropertyEnum *tab = NULL;
    uint32_t len = 0;
    if (JS_GetOwnPropertyNames(ctx, &tab, &len, Q2J(obj), JS_GPN_STRING_MASK | JS_GPN_ENUM_ONLY) < 0) {
        J2Q(JS_EXCEPTION, out_array);
        return -1;
    }
    JSValue arr = JS_NewArray(ctx);
    for (uint32_t i = 0; i < len; i++)
        JS_SetPropertyUint32(ctx, arr, i, JS_AtomToString(ctx, tab[i].atom));
    JS_FreePropertyEnum(ctx, tab, len);
    J2Q(arr, out_array);
    return 0;
}

int qjs_instanceof(JSContext *ctx, const qjs_value *v, const qjs_value *ctor) { return JS_IsInstanceOf(ctx, Q2J(v), Q2J(ctor)); }

int qjs_get_prototype(JSContext *ctx, const qjs_value *v, qjs_value *out)
{
    JSValue r = JS_GetPrototype(ctx, Q2J(v));
    J2Q(r, out);
    return JS_IsException(r) ? -1 : 0;
}

/* ---- bytes --------------------------------------------------------------- */

void qjs_new_uint8array_copy(JSContext *ctx, const uint8_t *data, size_t len, qjs_value *out) { J2Q(JS_NewUint8ArrayCopy(ctx, data, len), out); }
void qjs_new_arraybuffer_copy(JSContext *ctx, const uint8_t *data, size_t len, qjs_value *out) { J2Q(JS_NewArrayBufferCopy(ctx, data, len), out); }

const uint8_t *qjs_get_bytes(JSContext *ctx, const qjs_value *v, size_t *len)
{
    JSValue j = Q2J(v);
    if (JS_IsArrayBuffer(j))
        return JS_GetArrayBuffer(ctx, len, j);
    if (JS_GetTypedArrayType(j) < 0)
        return NULL;
    size_t offset = 0, length = 0, per_element = 0;
    JSValue buffer = JS_GetTypedArrayBuffer(ctx, j, &offset, &length, &per_element);
    if (JS_IsException(buffer))
        return NULL;
    size_t buffer_len = 0;
    uint8_t *data = JS_GetArrayBuffer(ctx, &buffer_len, buffer);
    JS_FreeValue(ctx, buffer); /* the typed array keeps the buffer alive */
    if (!data)
        return NULL;
    *len = length;
    return data + offset;
}

/* ---- functions and classes ---------------------------------------------- */

void qjs_new_function(JSContext *ctx, const char *name, int length, int magic, int is_constructor, qjs_value *out)
{
    if (!is_constructor) {
        host_closure_data *data = (host_closure_data *)malloc(sizeof(*data));
        if (!data) {
            J2Q(JS_ThrowOutOfMemory(ctx), out);
            return;
        }
        data->rt = JS_GetRuntime(ctx);
        data->magic = magic;
        data->constructing = 1;
        JSValue function = JS_NewCClosure(ctx, closure_trampoline, name, closure_finalizer,
                                          length, 0, data);
        if (JS_IsException(function)) free(data);
        else data->constructing = 0;
        J2Q(function, out);
        return;
    }
    /* Callable class finalization covers constructors as well as ordinary closures. */
    JSCFunctionType ft;
    ft.generic_magic = trampoline;
    JSValue template = JS_NewCFunction2(ctx, ft.generic, name, length, JS_CFUNC_constructor_magic, magic);
    if (JS_IsException(template)) { J2Q(template, out); return; }
    JSValue prototype = JS_GetPrototype(ctx, template);
    JS_FreeValue(ctx, template);
    if (JS_IsException(prototype)) { J2Q(prototype, out); return; }
    host_runtime_data *runtime = JS_GetRuntimeOpaque(JS_GetRuntime(ctx));
    JSValue function = JS_NewObjectProtoClass(ctx, prototype, runtime->constructor_class);
    JS_FreeValue(ctx, prototype);
    if (JS_IsException(function)) { J2Q(function, out); return; }
    host_closure_data *data = malloc(sizeof(*data));
    if (!data) {
        JS_FreeValue(ctx, function);
        J2Q(JS_ThrowOutOfMemory(ctx), out);
        return;
    }
    *data = (host_closure_data){ .rt = JS_GetRuntime(ctx), .magic = magic };
    JS_SetOpaque(function, data);
    JS_SetConstructorBit(ctx, function, true);
    JSValue function_name = JS_NewString(ctx, name);
    if (JS_IsException(function_name) ||
        JS_DefinePropertyValueStr(ctx, function, "name", function_name, JS_PROP_CONFIGURABLE) < 0 ||
        JS_DefinePropertyValueStr(ctx, function, "length", JS_NewInt32(ctx, length), JS_PROP_CONFIGURABLE) < 0) {
        JS_FreeValue(ctx, function);
        function = JS_EXCEPTION;
    }
    J2Q(function, out);
}

/* Symmetric transport obfuscation, not authentication. Reset for each blob. */
static void bytecode_xor(uint8_t *output, const uint8_t *input, size_t len)
{
    uint32_t state = UINT32_C(0xD3A2646D);
    for (size_t i = 0; i < len; ++i) {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        output[i] = input[i] ^ (uint8_t)(state >> 24);
    }
}

uint8_t *qjs_compile(JSContext *ctx, const char *utf8, size_t len, const char *filename, int flags, size_t *out_len)
{
    *out_len = 0;
    JSValue compiled = JS_Eval(ctx, utf8, len, filename, flags | JS_EVAL_FLAG_COMPILE_ONLY);
    if (JS_IsException(compiled)) return NULL;
    uint8_t *bytes = JS_WriteObject(ctx, out_len, compiled, JS_WRITE_OBJ_BYTECODE);
    JS_FreeValue(ctx, compiled);
    if (bytes) bytecode_xor(bytes, bytes, *out_len);
    return bytes;
}

void qjs_free_buffer(JSContext *ctx, void *buffer) { js_free(ctx, buffer); }
void qjs_compile_free(void *buffer) { free(buffer); }

int qjs_compile_source(const char *utf8, size_t len, const char *filename, int flags,
                       uint8_t **out_bytes, size_t *out_len, char **out_error)
{
    *out_bytes = NULL;
    *out_len = 0;
    *out_error = NULL;
    JSRuntime *rt = JS_NewRuntime();
    if (!rt) return -1;
    JSContext *ctx = JS_NewContext(rt);
    if (!ctx) { JS_FreeRuntime(rt); return -1; }
    size_t length;
    uint8_t *bytes = qjs_compile(ctx, utf8, len, filename, flags, &length);
    int status = -1;
    if (bytes) {
        *out_bytes = malloc(length);
        if (*out_bytes) {
            memcpy(*out_bytes, bytes, length);
            *out_len = length;
            status = 0;
        }
        js_free(ctx, bytes);
    } else {
        JSValue exception = JS_GetException(ctx);
        const char *message = JS_ToCString(ctx, exception);
        if (message) {
            size_t size = strlen(message) + 1;
            *out_error = malloc(size);
            if (*out_error) memcpy(*out_error, message, size);
            JS_FreeCString(ctx, message);
        }
        JS_FreeValue(ctx, exception);
    }
    JS_FreeContext(ctx);
    JS_FreeRuntime(rt);
    return status;
}

int qjs_eval_bytecode(JSContext *ctx, const uint8_t *bytes, size_t len, qjs_value *out)
{
    /* JS_ReadObject copies its input without JS_READ_OBJ_ROM. */
    uint8_t *decoded = js_malloc(ctx, len ? len : 1);
    if (!decoded) { J2Q(JS_EXCEPTION, out); return -1; }
    bytecode_xor(decoded, bytes, len);
    JSValue compiled = JS_ReadObject(ctx, decoded, len, JS_READ_OBJ_BYTECODE);
    js_free(ctx, decoded);
    if (JS_IsException(compiled)) { J2Q(compiled, out); return -1; }
    if (JS_VALUE_GET_TAG(compiled) == JS_TAG_MODULE && JS_ResolveModule(ctx, compiled) < 0) {
        JS_FreeValue(ctx, compiled);
        J2Q(JS_EXCEPTION, out);
        return -1;
    }
    JSValue result = JS_EvalFunction(ctx, compiled); /* consumes compiled */
    J2Q(result, out);
    return JS_IsException(result) ? -1 : 0;
}

static int call_common(JSValue r, qjs_value *out)
{
    J2Q(r, out);
    return JS_IsException(r) ? -1 : 0;
}

int qjs_call(JSContext *ctx, const qjs_value *func, const qjs_value *this_val, int argc, const qjs_value *argv, qjs_value *out)
{
    JSValue stack_args[8];
    JSValue *args = stack_args;
    if (argc > 8) {
        args = (JSValue *)malloc((size_t)argc * sizeof(JSValue));
        if (!args)
            return call_common(JS_ThrowOutOfMemory(ctx), out);
    }
    for (int i = 0; i < argc; i++)
        args[i] = Q2J(&argv[i]);
    JSValue r = JS_Call(ctx, Q2J(func), this_val ? Q2J(this_val) : JS_UNDEFINED, argc, args);
    if (args != stack_args)
        free(args);
    return call_common(r, out);
}

int qjs_call_constructor(JSContext *ctx, const qjs_value *func, int argc, const qjs_value *argv, qjs_value *out)
{
    JSValue stack_args[8];
    JSValue *args = stack_args;
    if (argc > 8) {
        args = (JSValue *)malloc((size_t)argc * sizeof(JSValue));
        if (!args)
            return call_common(JS_ThrowOutOfMemory(ctx), out);
    }
    for (int i = 0; i < argc; i++)
        args[i] = Q2J(&argv[i]);
    JSValue r = JS_CallConstructor(ctx, Q2J(func), argc, args);
    if (args != stack_args)
        free(args);
    return call_common(r, out);
}

int qjs_eval(JSContext *ctx, const char *utf8, size_t len, const char *filename, int flags, qjs_value *out)
{
    /* JS_Eval requires input[len] == 0: copy into a zero-terminated buffer. */
    char *buf = (char *)malloc(len + 1);
    if (!buf)
        return call_common(JS_ThrowOutOfMemory(ctx), out);
    memcpy(buf, utf8, len);
    buf[len] = 0;
    JSValue r = JS_Eval(ctx, buf, len, filename ? filename : "<eval>", flags);
    free(buf);
    return call_common(r, out);
}

uint32_t qjs_new_class(JSRuntime *rt, const char *name)
{
    JSClassID id = 0;
    JS_NewClassID(rt, &id);
    JSClassDef def;
    memset(&def, 0, sizeof(def));
    def.class_name = name;
    def.finalizer = class_finalizer;
    if (JS_NewClass(rt, id, &def) < 0)
        return 0;
    return id;
}

void qjs_new_object_class(JSContext *ctx, uint32_t class_id, void *opaque, qjs_value *out)
{
    JSValue obj = JS_NewObjectClass(ctx, (int)class_id);
    if (!JS_IsException(obj))
        JS_SetOpaque(obj, opaque);
    J2Q(obj, out);
}

void qjs_new_object_proto_class(JSContext *ctx, const qjs_value *proto, uint32_t class_id, void *opaque, qjs_value *out)
{
    JSValue obj = JS_NewObjectProtoClass(ctx, Q2J(proto), class_id);
    if (!JS_IsException(obj))
        JS_SetOpaque(obj, opaque);
    J2Q(obj, out);
}

uint32_t qjs_get_class_id(const qjs_value *v) { return JS_GetClassID(Q2J(v)); }
void *qjs_get_opaque(const qjs_value *v, uint32_t class_id) { return JS_GetOpaque(Q2J(v), class_id); }
void qjs_set_class_proto(JSContext *ctx, uint32_t class_id, const qjs_value *proto) { JS_SetClassProto(ctx, class_id, Q2J(proto)); }
void qjs_get_class_proto(JSContext *ctx, uint32_t class_id, qjs_value *out) { J2Q(JS_GetClassProto(ctx, class_id), out); }
int qjs_set_constructor(JSContext *ctx, const qjs_value *func, const qjs_value *proto) { return JS_SetConstructor(ctx, Q2J(func), Q2J(proto)); }

/* ---- errors -------------------------------------------------------------- */

static void throw_with_message(JSContext *ctx, JSValue error, const uint16_t *message, size_t len, qjs_value *out_exception)
{
    if (!JS_IsException(error)) {
        JSValue text = JS_NewStringUTF16(ctx, message, len);
        JS_DefinePropertyValueStr(ctx, error, "message", text, JS_PROP_WRITABLE | JS_PROP_CONFIGURABLE);
    }
    J2Q(JS_Throw(ctx, error), out_exception);
}

void qjs_throw_error(JSContext *ctx, const uint16_t *message, size_t len, qjs_value *out_exception)
{
    throw_with_message(ctx, JS_NewError(ctx), message, len, out_exception);
}

void qjs_throw_type_error(JSContext *ctx, const uint16_t *message, size_t len, qjs_value *out_exception)
{
    /* Build a TypeError through the global constructor so instanceof TypeError holds. */
    JSValue global = JS_GetGlobalObject(ctx);
    JSValue ctor = JS_GetPropertyStr(ctx, global, "TypeError");
    JSValue text = JS_NewStringUTF16(ctx, message, len);
    JSValue error = JS_CallConstructor(ctx, ctor, 1, &text);
    JS_FreeValue(ctx, text);
    JS_FreeValue(ctx, ctor);
    JS_FreeValue(ctx, global);
    J2Q(JS_Throw(ctx, error), out_exception);
}

void qjs_throw(JSContext *ctx, const qjs_value *error, qjs_value *out_exception) { J2Q(JS_Throw(ctx, Q2J(error)), out_exception); }
void qjs_get_exception(JSContext *ctx, qjs_value *out) { J2Q(JS_GetException(ctx), out); }
int qjs_has_exception(JSContext *ctx) { return JS_HasException(ctx); }

/* ---- promises ------------------------------------------------------------ */

void qjs_new_promise(JSContext *ctx, qjs_value *out_promise, qjs_value *out_resolve, qjs_value *out_reject)
{
    JSValue funcs[2] = { JS_UNDEFINED, JS_UNDEFINED };
    JSValue promise = JS_NewPromiseCapability(ctx, funcs);
    J2Q(promise, out_promise);
    J2Q(funcs[0], out_resolve);
    J2Q(funcs[1], out_reject);
}

int qjs_promise_state(JSContext *ctx, const qjs_value *promise)
{
    JSValue j = Q2J(promise);
    if (!JS_IsPromise(j))
        return -1;
    return (int)JS_PromiseState(ctx, j);
}

void qjs_promise_result(JSContext *ctx, const qjs_value *promise, qjs_value *out) { J2Q(JS_PromiseResult(ctx, Q2J(promise)), out); }
int qjs_is_job_pending(JSRuntime *rt) { return JS_IsJobPending(rt); }

int qjs_execute_pending_job(JSRuntime *rt, JSContext **ctx_out)
{
    return JS_ExecutePendingJob(rt, ctx_out);
}
