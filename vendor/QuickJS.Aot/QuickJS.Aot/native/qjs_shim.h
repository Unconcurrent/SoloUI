/*
 * qjs_shim: a flat, pointer-based C ABI over quickjs-ng for the .NET binding.
 *
 * Why a shim: JSValue is a 16-byte struct on 64-bit builds but a NaN-boxed uint64 on
 * 32-bit builds, and half of the QuickJS API (JS_FreeValue, JS_NewInt32, JS_IsUndefined, ...)
 * is static inline in quickjs.h. The shim gives the managed side one fixed 16-byte value
 * type (qjs_value) on every platform, passes values by pointer so no struct-by-value ABI
 * rules apply, and exports the inline helpers as real functions. Every function here is
 * callable through a blittable P/Invoke, which is what keeps the binding Native AOT clean.
 *
 * Ownership follows QuickJS: functions that "return" a value into an out parameter hand the
 * caller a reference that must be released with qjs_free_value; functions whose parameter is
 * documented as "consumed" take that reference over. Everything else borrows.
 */
#ifndef QJS_SHIM_H
#define QJS_SHIM_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#if defined(QJS_STATIC)
#  define QJS_API
#elif defined(_WIN32)
#  define QJS_API __declspec(dllexport)
#else
#  define QJS_API __attribute__((visibility("default")))
#endif

typedef struct JSRuntime JSRuntime;
typedef struct JSContext JSContext;

/* Fixed-size container for a JSValue; opaque to the managed side. */
typedef struct qjs_value { uint64_t a, b; } qjs_value;

/* Simplified type of a value, see qjs_typeof. */
enum qjs_type {
    QJS_TYPE_UNDEFINED = 0,
    QJS_TYPE_NULL = 1,
    QJS_TYPE_BOOL = 2,
    QJS_TYPE_INT = 3,
    QJS_TYPE_FLOAT = 4,
    QJS_TYPE_STRING = 5,
    QJS_TYPE_SYMBOL = 6,
    QJS_TYPE_OBJECT = 7,
    QJS_TYPE_FUNCTION = 8,
    QJS_TYPE_BIGINT = 9,
    QJS_TYPE_EXCEPTION = 10,
    QJS_TYPE_OTHER = 11,
};

/* Host callbacks, installed once per process with qjs_set_host_callbacks. */
typedef void (*qjs_host_call_fn)(JSContext *ctx, const qjs_value *this_val, int argc,
                                 const qjs_value *argv, int magic, qjs_value *result);
typedef void (*qjs_host_finalize_fn)(JSRuntime *rt, uint32_t class_id, void *opaque);
typedef int (*qjs_host_interrupt_fn)(JSRuntime *rt, void *opaque);

QJS_API void qjs_set_host_callbacks(qjs_host_call_fn call, qjs_host_finalize_fn finalize, qjs_host_interrupt_fn interrupt);
QJS_API const char *qjs_version(void);

/* runtime / context */
QJS_API JSRuntime *qjs_runtime_new(void);
QJS_API void qjs_runtime_free(JSRuntime *rt);
QJS_API void qjs_runtime_set_opaque(JSRuntime *rt, void *opaque);
QJS_API void *qjs_runtime_get_opaque(JSRuntime *rt);
QJS_API void qjs_set_memory_limit(JSRuntime *rt, size_t limit);
QJS_API void qjs_set_max_stack_size(JSRuntime *rt, size_t size);
QJS_API void qjs_set_interrupt_handler(JSRuntime *rt, void *opaque, int enabled);
QJS_API void qjs_update_stack_top(JSRuntime *rt);
QJS_API void qjs_run_gc(JSRuntime *rt);
QJS_API int64_t qjs_memory_used(JSRuntime *rt);
QJS_API JSContext *qjs_context_new(JSRuntime *rt);
QJS_API void qjs_context_free(JSContext *ctx);
QJS_API JSRuntime *qjs_context_runtime(JSContext *ctx);
QJS_API void qjs_context_set_opaque(JSContext *ctx, void *opaque);
QJS_API void *qjs_context_get_opaque(JSContext *ctx);

/* value lifetime */
QJS_API void qjs_free_value(JSContext *ctx, const qjs_value *v);
QJS_API void qjs_free_value_rt(JSRuntime *rt, const qjs_value *v);
QJS_API void qjs_dup_value(JSContext *ctx, const qjs_value *v, qjs_value *out);

/* constants and primitives */
QJS_API void qjs_undefined(qjs_value *out);
QJS_API void qjs_null(qjs_value *out);
QJS_API void qjs_exception(qjs_value *out);
QJS_API void qjs_new_bool(int v, qjs_value *out);
QJS_API void qjs_new_int32(int32_t v, qjs_value *out);
QJS_API void qjs_new_int64(JSContext *ctx, int64_t v, qjs_value *out);
QJS_API void qjs_new_float64(double v, qjs_value *out);
QJS_API void qjs_new_bigint64(JSContext *ctx, int64_t v, qjs_value *out);
QJS_API void qjs_new_string_utf16(JSContext *ctx, const uint16_t *chars, size_t len, qjs_value *out);
QJS_API void qjs_new_string_utf8(JSContext *ctx, const char *utf8, size_t len, qjs_value *out);
QJS_API void qjs_new_date(JSContext *ctx, double epoch_ms, qjs_value *out);

/* inspection and conversion */
QJS_API int qjs_typeof(JSContext *ctx, const qjs_value *v);
QJS_API int qjs_is_exception(const qjs_value *v);
QJS_API int qjs_is_array(const qjs_value *v);
QJS_API int qjs_is_date(const qjs_value *v);
QJS_API int qjs_is_error(const qjs_value *v);
QJS_API int qjs_is_promise(const qjs_value *v);
QJS_API int qjs_is_function(JSContext *ctx, const qjs_value *v);
QJS_API int qjs_is_bytes(const qjs_value *v); /* ArrayBuffer or typed array */
QJS_API int qjs_to_bool(JSContext *ctx, const qjs_value *v);            /* -1 on exception */
QJS_API int qjs_to_int32(JSContext *ctx, const qjs_value *v, int32_t *out);
QJS_API int qjs_to_int64(JSContext *ctx, const qjs_value *v, int64_t *out);
QJS_API int qjs_to_float64(JSContext *ctx, const qjs_value *v, double *out);
QJS_API int qjs_to_bigint64(JSContext *ctx, const qjs_value *v, int64_t *out);
QJS_API int qjs_get_int32(const qjs_value *v);       /* raw, only valid when typeof == INT */
QJS_API double qjs_get_float64(const qjs_value *v);  /* raw, only valid when typeof == FLOAT */
QJS_API int qjs_get_bool(const qjs_value *v);        /* raw, only valid when typeof == BOOL */
/* UTF-16 view of ToString(v); free with qjs_free_string_utf16. NULL on exception. */
QJS_API const uint16_t *qjs_to_string_utf16(JSContext *ctx, const qjs_value *v, size_t *len);
QJS_API void qjs_free_string_utf16(JSContext *ctx, const uint16_t *s);
QJS_API int qjs_json_stringify(JSContext *ctx, const qjs_value *v, qjs_value *out);
QJS_API int qjs_json_parse(JSContext *ctx, const uint16_t *json, size_t len, qjs_value *out);

/* objects, arrays, properties */
QJS_API void qjs_new_object(JSContext *ctx, qjs_value *out);
QJS_API void qjs_new_array(JSContext *ctx, qjs_value *out);
QJS_API void qjs_get_global(JSContext *ctx, qjs_value *out);
QJS_API int qjs_get_property(JSContext *ctx, const qjs_value *obj, const char *name, qjs_value *out);
QJS_API int qjs_set_property(JSContext *ctx, const qjs_value *obj, const char *name, const qjs_value *value); /* value consumed */
QJS_API int qjs_define_value(JSContext *ctx, const qjs_value *obj, const char *name, const qjs_value *value, int flags); /* value consumed */
QJS_API int qjs_define_getset(JSContext *ctx, const qjs_value *obj, const char *name, const qjs_value *getter, const qjs_value *setter, int flags); /* both consumed */
QJS_API int qjs_has_property(JSContext *ctx, const qjs_value *obj, const char *name);
QJS_API int qjs_delete_property(JSContext *ctx, const qjs_value *obj, const char *name);
QJS_API int qjs_get_index(JSContext *ctx, const qjs_value *obj, uint32_t index, qjs_value *out);
QJS_API int qjs_set_index(JSContext *ctx, const qjs_value *obj, uint32_t index, const qjs_value *value); /* value consumed */
QJS_API int qjs_get_length(JSContext *ctx, const qjs_value *obj, int64_t *out);
QJS_API int qjs_object_keys(JSContext *ctx, const qjs_value *obj, qjs_value *out_array); /* own enumerable string keys */
QJS_API int qjs_instanceof(JSContext *ctx, const qjs_value *v, const qjs_value *ctor);
QJS_API int qjs_get_prototype(JSContext *ctx, const qjs_value *v, qjs_value *out);

/* bytes */
QJS_API void qjs_new_uint8array_copy(JSContext *ctx, const uint8_t *data, size_t len, qjs_value *out);
QJS_API void qjs_new_arraybuffer_copy(JSContext *ctx, const uint8_t *data, size_t len, qjs_value *out);
/* Pointer into the buffer of an ArrayBuffer or typed array; valid while the value is alive. NULL if not bytes. */
QJS_API const uint8_t *qjs_get_bytes(JSContext *ctx, const qjs_value *v, size_t *len);

/* functions and classes */
QJS_API void qjs_new_function(JSContext *ctx, const char *name, int length, int magic, int is_constructor, qjs_value *out);
QJS_API int qjs_call(JSContext *ctx, const qjs_value *func, const qjs_value *this_val, int argc, const qjs_value *argv, qjs_value *out);
QJS_API int qjs_call_constructor(JSContext *ctx, const qjs_value *func, int argc, const qjs_value *argv, qjs_value *out);
QJS_API int qjs_eval(JSContext *ctx, const char *utf8, size_t len, const char *filename, int flags, qjs_value *out);
QJS_API uint8_t *qjs_compile(JSContext *ctx, const char *utf8, size_t len, const char *filename, int flags, size_t *out_len);
QJS_API void qjs_free_buffer(JSContext *ctx, void *buffer);
QJS_API int qjs_eval_bytecode(JSContext *ctx, const uint8_t *bytes, size_t len, qjs_value *out);
/* Standalone build-time compiler. Both output buffers are released with qjs_compile_free. */
QJS_API int qjs_compile_source(const char *utf8, size_t len, const char *filename, int flags,
                               uint8_t **out_bytes, size_t *out_len, char **out_error);
QJS_API void qjs_compile_free(void *buffer);
QJS_API uint32_t qjs_new_class(JSRuntime *rt, const char *name);
QJS_API void qjs_new_object_class(JSContext *ctx, uint32_t class_id, void *opaque, qjs_value *out);
QJS_API void qjs_new_object_proto_class(JSContext *ctx, const qjs_value *proto, uint32_t class_id, void *opaque, qjs_value *out);
QJS_API uint32_t qjs_get_class_id(const qjs_value *v);
QJS_API void *qjs_get_opaque(const qjs_value *v, uint32_t class_id);
QJS_API void qjs_set_class_proto(JSContext *ctx, uint32_t class_id, const qjs_value *proto); /* proto consumed */
QJS_API void qjs_get_class_proto(JSContext *ctx, uint32_t class_id, qjs_value *out);
QJS_API int qjs_set_constructor(JSContext *ctx, const qjs_value *func, const qjs_value *proto);

/* errors */
QJS_API void qjs_throw_error(JSContext *ctx, const uint16_t *message, size_t len, qjs_value *out_exception);
QJS_API void qjs_throw_type_error(JSContext *ctx, const uint16_t *message, size_t len, qjs_value *out_exception);
QJS_API void qjs_throw(JSContext *ctx, const qjs_value *error, qjs_value *out_exception); /* error consumed */
QJS_API void qjs_get_exception(JSContext *ctx, qjs_value *out);
QJS_API int qjs_has_exception(JSContext *ctx);

/* promises and jobs */
QJS_API void qjs_new_promise(JSContext *ctx, qjs_value *out_promise, qjs_value *out_resolve, qjs_value *out_reject);
QJS_API int qjs_promise_state(JSContext *ctx, const qjs_value *promise); /* 0 pending, 1 fulfilled, 2 rejected, -1 not a promise */
QJS_API void qjs_promise_result(JSContext *ctx, const qjs_value *promise, qjs_value *out);
QJS_API int qjs_is_job_pending(JSRuntime *rt);
/* Runs pending jobs until none are left. Returns the count, or -(count+1) if a job threw (exception left on *ctx_out). */
QJS_API int qjs_execute_pending_job(JSRuntime *rt, JSContext **ctx_out);

#ifdef __cplusplus
}
#endif
#endif
