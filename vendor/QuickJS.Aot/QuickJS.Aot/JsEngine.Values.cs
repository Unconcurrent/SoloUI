using QuickJS.Aot.Native;

namespace QuickJS.Aot;

public sealed unsafe partial class JsEngine
{
    public void Release(JsValue value) => ReleaseValue(value);

    public JsValue Retain(JsValue value) => RegisterValue(Dup(value.Raw), owned: true);

    internal QjsValue TakeRaw(JsValue value) => TakeValue(value);

    public JsType TypeOf(JsValue value)
    {
        AssertOwnerThread();
        var raw = value.Raw;
        return (JsType)Qjs.qjs_typeof(Context, &raw);
    }

    public bool IsUndefined(JsValue value) => TypeOf(value) == JsType.Undefined;
    public bool IsNull(JsValue value) => TypeOf(value) == JsType.Null;
    public bool IsNullish(JsValue value) => TypeOf(value) is JsType.Undefined or JsType.Null;
    public bool IsNumber(JsValue value) => TypeOf(value) is JsType.Int or JsType.Float;
    public bool IsString(JsValue value) => TypeOf(value) == JsType.String;
    public bool IsBoolean(JsValue value) => TypeOf(value) == JsType.Bool;
    public bool IsObject(JsValue value) => TypeOf(value) is JsType.Object or JsType.Function;
    public bool IsFunction(JsValue value) => TypeOf(value) == JsType.Function;
    public bool IsArray(JsValue value) { var raw = value.Raw; return Qjs.qjs_is_array(&raw) != 0; }
    public bool IsDate(JsValue value) { var raw = value.Raw; return Qjs.qjs_is_date(&raw) != 0; }
    public bool IsError(JsValue value) { var raw = value.Raw; return Qjs.qjs_is_error(&raw) != 0; }
    public bool IsPromise(JsValue value) { var raw = value.Raw; return Qjs.qjs_is_promise(&raw) != 0; }
    public bool IsBytes(JsValue value) { var raw = value.Raw; return Qjs.qjs_is_bytes(&raw) != 0; }
    public bool IsHostObject(JsValue value) => TryGetHostObject(value, out _);

    public string ToString(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        nuint length;
        var chars = Qjs.qjs_to_string_utf16(Context, &raw, &length);
        if (chars is null)
            throw TakeException();
        try { return new string(chars, 0, checked((int)length)); }
        finally { Qjs.qjs_free_string_utf16(Context, chars); }
    }

    public bool ToBoolean(JsValue value)
    {
        var raw = value.Raw;
        var result = Qjs.qjs_to_bool(Context, &raw);
        if (result < 0) throw TakeException();
        return result != 0;
    }

    public int ToInt32(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        int result;
        if (Qjs.qjs_to_int32(Context, &raw, &result) < 0) throw TakeException();
        return result;
    }

    public long ToInt64(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        long result;
        var status = TypeOf(value) == JsType.BigInt
            ? Qjs.qjs_to_bigint64(Context, &raw, &result)
            : Qjs.qjs_to_int64(Context, &raw, &result);
        if (status < 0) throw TakeException();
        return result;
    }

    public double ToDouble(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        double result;
        if (Qjs.qjs_to_float64(Context, &raw, &result) < 0) throw TakeException();
        return result;
    }

    public byte[] ToBytes(JsValue value)
    {
        var raw = value.Raw;
        nuint length;
        var data = Qjs.qjs_get_bytes(Context, &raw, &length);
        if (data is null) throw new InvalidCastException("value is not an ArrayBuffer or typed array");
        return new ReadOnlySpan<byte>(data, checked((int)length)).ToArray();
    }

    public DateTimeOffset ToDateTimeOffset(JsValue value) => DateTimeOffset.FromUnixTimeMilliseconds((long)ToDouble(value));

    public object? ToHostObject(JsValue value) => TryGetHostObject(value, out var target) ? target : null;
    public T? ToHostObject<T>(JsValue value) where T : class => ToHostObject(value) as T;

    public string ToJson(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        QjsValue result;
        if (Qjs.qjs_json_stringify(Context, &raw, &result) < 0) throw TakeException();
        var text = RegisterValue(result, owned: true);
        try { return IsUndefined(text) ? "undefined" : ToString(text); }
        finally { ReleaseValue(text); }
    }

    public JsValue GetProperty(JsValue value, string name)
    {
        EnterJavaScript();
        var raw = value.Raw;
        var utf8 = Utf8.Z(name);
        fixed (byte* pointer = utf8)
        {
            QjsValue result;
            if (Qjs.qjs_get_property(Context, &raw, pointer, &result) < 0) throw TakeException();
            return RegisterValue(result, owned: true);
        }
    }

    public void SetProperty(JsValue target, string name, JsValue value)
    {
        EnterJavaScript();
        var targetRaw = target.Raw;
        var copy = Dup(value.Raw);
        var utf8 = Utf8.Z(name);
        fixed (byte* pointer = utf8)
            if (Qjs.qjs_set_property(Context, &targetRaw, pointer, &copy) < 0) throw TakeException();
    }

    public void SetProperty(JsValue target, string name, object? value)
    {
        var converted = From(value);
        try { SetProperty(target, name, converted); }
        finally { ReleaseValue(converted); }
    }

    public void DefineConstant(JsValue target, string name, JsValue value, bool enumerable = true)
    {
        EnterJavaScript();
        var targetRaw = target.Raw;
        var copy = Dup(value.Raw);
        var utf8 = Utf8.Z(name);
        fixed (byte* pointer = utf8)
            if (Qjs.qjs_define_value(Context, &targetRaw, pointer, &copy, enumerable ? Qjs.PropEnumerable : 0) < 0) throw TakeException();
    }

    internal void DefineAccessor(JsValue target, string name, JsValue? getter, JsValue? setter, bool enumerable = true)
    {
        EnterJavaScript();
        var targetRaw = target.Raw;
        var get = getter is { } g ? Dup(g.Raw) : UndefinedRaw();
        var set = setter is { } s ? Dup(s.Raw) : UndefinedRaw();
        var utf8 = Utf8.Z(name);
        fixed (byte* pointer = utf8)
            if (Qjs.qjs_define_getset(Context, &targetRaw, pointer, &get, &set,
                    Qjs.PropConfigurable | (enumerable ? Qjs.PropEnumerable : 0)) < 0) throw TakeException();
    }

    public bool HasProperty(JsValue value, string name)
    {
        EnterJavaScript();
        var raw = value.Raw;
        var utf8 = Utf8.Z(name);
        fixed (byte* pointer = utf8)
        {
            var result = Qjs.qjs_has_property(Context, &raw, pointer);
            if (result < 0) throw TakeException();
            return result != 0;
        }
    }

    public bool DeleteProperty(JsValue value, string name)
    {
        EnterJavaScript();
        var raw = value.Raw;
        var utf8 = Utf8.Z(name);
        fixed (byte* pointer = utf8)
        {
            var result = Qjs.qjs_delete_property(Context, &raw, pointer);
            if (result < 0) throw TakeException();
            return result != 0;
        }
    }

    public JsValue GetIndex(JsValue value, uint index)
    {
        EnterJavaScript();
        var raw = value.Raw;
        QjsValue result;
        if (Qjs.qjs_get_index(Context, &raw, index, &result) < 0) throw TakeException();
        return RegisterValue(result, owned: true);
    }

    public void SetIndex(JsValue target, uint index, JsValue value)
    {
        EnterJavaScript();
        var targetRaw = target.Raw;
        var copy = Dup(value.Raw);
        if (Qjs.qjs_set_index(Context, &targetRaw, index, &copy) < 0) throw TakeException();
    }

    public long GetLength(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        long result;
        if (Qjs.qjs_get_length(Context, &raw, &result) < 0) throw TakeException();
        return result;
    }

    public string[] GetKeys(JsValue value)
    {
        EnterJavaScript();
        var raw = value.Raw;
        QjsValue arrayRaw;
        if (Qjs.qjs_object_keys(Context, &raw, &arrayRaw) < 0) throw TakeException();
        var array = RegisterValue(arrayRaw, owned: true);
        try
        {
            var count = checked((int)GetLength(array));
            var result = new string[count];
            for (var i = 0; i < count; i++)
            {
                var key = GetIndex(array, (uint)i);
                try { result[i] = ToString(key); }
                finally { ReleaseValue(key); }
            }
            return result;
        }
        finally { ReleaseValue(array); }
    }

    public bool InstanceOf(JsValue value, JsValue constructor)
    {
        EnterJavaScript();
        var raw = value.Raw;
        var constructorRaw = constructor.Raw;
        var result = Qjs.qjs_instanceof(Context, &raw, &constructorRaw);
        if (result < 0) throw TakeException();
        return result != 0;
    }

    public JsValue Call(JsValue function, JsValue? thisValue, params ReadOnlySpan<JsValue> arguments)
    {
        EnterJavaScript();
        var rawArguments = arguments.Length <= 8 ? stackalloc QjsValue[8] : new QjsValue[arguments.Length];
        for (var i = 0; i < arguments.Length; i++) rawArguments[i] = arguments[i].Raw;
        var functionRaw = function.Raw;
        var receiverRaw = thisValue is { } receiver ? receiver.Raw : UndefinedRaw();
        QjsValue result;
        fixed (QjsValue* pointer = rawArguments)
            if (Qjs.qjs_call(Context, &functionRaw, &receiverRaw, arguments.Length, pointer, &result) < 0) throw TakeException();
        return RegisterValue(result, owned: true);
    }

    public JsValue Call(JsValue function, JsValue? thisValue, params object?[] arguments)
    {
        var converted = new JsValue[arguments.Length];
        try
        {
            for (var i = 0; i < arguments.Length; i++) converted[i] = From(arguments[i]);
            return Call(function, thisValue, converted);
        }
        finally
        {
            for (var i = converted.Length - 1; i >= 0; i--) ReleaseValue(converted[i]);
        }
    }

    public JsValue Construct(JsValue function, params ReadOnlySpan<JsValue> arguments)
    {
        EnterJavaScript();
        var rawArguments = arguments.Length <= 8 ? stackalloc QjsValue[8] : new QjsValue[arguments.Length];
        for (var i = 0; i < arguments.Length; i++) rawArguments[i] = arguments[i].Raw;
        var functionRaw = function.Raw;
        QjsValue result;
        fixed (QjsValue* pointer = rawArguments)
            if (Qjs.qjs_call_constructor(Context, &functionRaw, arguments.Length, pointer, &result) < 0) throw TakeException();
        return RegisterValue(result, owned: true);
    }
}
