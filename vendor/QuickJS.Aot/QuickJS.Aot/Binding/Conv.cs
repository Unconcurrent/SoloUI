using System.ComponentModel;
using System.Globalization;

namespace QuickJS.Aot.Binding;

/// <summary>
/// Conversion and overload-matching helpers used by generated bindings. Public because generated
/// code lives in the consumer's assembly; not meant to be called by hand.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class Conv
{
    // ---- matching (overload resolution) ----

    public static bool IsString(JsEngine engine, JsValue v) => engine.TypeOf(v) == JsType.String;
    public static bool IsNumber(JsEngine engine, JsValue v) => engine.TypeOf(v) is JsType.Int or JsType.Float or JsType.BigInt;
    public static bool IsInteger(JsEngine engine, JsValue v) => engine.TypeOf(v) is JsType.Int or JsType.BigInt || (engine.TypeOf(v) == JsType.Float && IsIntegral(engine.ToDouble(v)));
    public static bool MatchesInt32(JsEngine engine, JsValue v)
    {
        var type = engine.TypeOf(v);
        if (type == JsType.Int) return true;
        if (type != JsType.Float) return false;
        double value = engine.ToDouble(v);
        return value is >= int.MinValue and <= int.MaxValue && IsIntegral(value);
    }
    public static bool IsBool(JsEngine engine, JsValue v) => engine.TypeOf(v) == JsType.Bool;
    public static bool IsNullish(JsEngine engine, JsValue v) => engine.IsNullish(v);
    public static bool IsFunction(JsEngine engine, JsValue v) => engine.TypeOf(v) == JsType.Function;
    public static bool IsArrayLike(JsEngine engine, JsValue v) => engine.IsArray(v);
    public static bool IsBytes(JsEngine engine, JsValue v) => engine.IsBytes(v) || engine.IsArray(v);
    public static bool IsDate(JsEngine engine, JsValue v) => engine.IsDate(v) || IsNumber(engine, v) || IsString(engine, v);
    public static bool IsHost<T>(JsEngine engine, JsValue v) => engine.ToHostObject(v) is T;
    public static bool IsHostOrNull<T>(JsEngine engine, JsValue v) where T : class => engine.IsNullish(v) || engine.ToHostObject(v) is T;
    public static bool IsAny(JsEngine engine, JsValue v) => true;
    public static bool IsEnum(JsEngine engine, JsValue v) => IsNumber(engine, v) || IsString(engine, v);
    public static bool IsObjectLike(JsEngine engine, JsValue v) => engine.TypeOf(v) == JsType.Object;

    private static bool IsIntegral(double d) => d == Math.Floor(d) && !double.IsInfinity(d);

    // ---- JS -> .NET ----

    public static string? ToStringOrNull(JsEngine engine, JsValue v) => engine.IsNullish(v) ? null : engine.ToString(v);
    public static string ToString(JsEngine engine, JsValue v) => engine.IsNullish(v) ? "" : engine.ToString(v);
    public static bool ToBool(JsEngine engine, JsValue v) => engine.ToBoolean(v);
    public static char ToChar(JsEngine engine, JsValue v)
    {
        if (IsNumber(engine, v))
            return (char)engine.ToInt32(v);
        var s = engine.ToString(v);
        return s.Length > 0 ? s[0] : '\0';
    }
    public static sbyte ToSByte(JsEngine engine, JsValue v) => checked((sbyte)engine.ToInt32(v));
    public static byte ToByte(JsEngine engine, JsValue v) => checked((byte)engine.ToInt32(v));
    public static short ToInt16(JsEngine engine, JsValue v) => checked((short)engine.ToInt32(v));
    public static ushort ToUInt16(JsEngine engine, JsValue v) => checked((ushort)engine.ToInt32(v));
    public static int ToInt32(JsEngine engine, JsValue v) => engine.ToInt32(v);
    public static uint ToUInt32(JsEngine engine, JsValue v) => checked((uint)engine.ToInt64(v));
    public static long ToInt64(JsEngine engine, JsValue v) => engine.ToInt64(v);
    public static ulong ToUInt64(JsEngine engine, JsValue v) => checked((ulong)engine.ToInt64(v));
    public static float ToSingle(JsEngine engine, JsValue v) => (float)engine.ToDouble(v);
    public static double ToDouble(JsEngine engine, JsValue v) => engine.ToDouble(v);
    public static decimal ToDecimal(JsEngine engine, JsValue v) => (decimal)engine.ToDouble(v);
    public static nint ToIntPtr(JsEngine engine, JsValue v) => (nint)engine.ToInt64(v);
    public static nuint ToUIntPtr(JsEngine engine, JsValue v) => (nuint)engine.ToInt64(v);
    public static byte[] ToBytes(JsEngine engine, JsValue v)
    {
        if (engine.IsBytes(v))
            return engine.ToBytes(v);
        var length = (int)engine.GetLength(v);
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            var item = engine.GetIndex(v, (uint)i);
            try { bytes[i] = checked((byte)engine.ToInt32(item)); }
            finally { engine.Release(item); }
        }
        return bytes;
    }

    public static DateTimeOffset ToDateTimeOffset(JsEngine engine, JsValue v)
    {
        if (engine.IsDate(v) || IsNumber(engine, v))
            return DateTimeOffset.FromUnixTimeMilliseconds((long)engine.ToDouble(v));
        return DateTimeOffset.Parse(engine.ToString(v), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
    }

    public static DateTime ToDateTime(JsEngine engine, JsValue v) => ToDateTimeOffset(engine, v).UtcDateTime;
    public static TimeSpan ToTimeSpan(JsEngine engine, JsValue v) => IsNumber(engine, v) ? TimeSpan.FromMilliseconds(engine.ToDouble(v)) : TimeSpan.Parse(engine.ToString(v), CultureInfo.InvariantCulture);
    public static Guid ToGuid(JsEngine engine, JsValue v) => Guid.Parse(engine.ToString(v));
    public static Uri ToUri(JsEngine engine, JsValue v) => engine.ToHostObject(v) as Uri ?? new Uri(engine.ToString(v));
    public static object? ToObject(JsEngine engine, JsValue v) => engine.ToBindingObject(v);
    public static JsValue ToJsValue(JsEngine engine, JsValue v) => engine.Retain(v);

    public static TEnum ToEnum<TEnum>(JsEngine engine, JsValue v) where TEnum : struct, Enum
    {
        if (IsNumber(engine, v))
            return (TEnum)Enum.ToObject(typeof(TEnum), engine.ToInt64(v));
        return Enum.Parse<TEnum>(engine.ToString(v), ignoreCase: true);
    }

    public static T ToHost<T>(JsEngine engine, JsValue v) where T : class =>
        engine.ToHostObject(v) as T ?? throw new JsTypeError($"expected a {typeof(T).Name}, got {Describe(engine, v)}");

    public static T? ToHostOrNull<T>(JsEngine engine, JsValue v) where T : class =>
        engine.IsNullish(v) ? null : ToHost<T>(engine, v);

    public static T ToHostStruct<T>(JsEngine engine, JsValue v) where T : struct =>
        engine.ToHostObject(v) is T t ? t : throw new JsTypeError($"expected a {typeof(T).Name}, got {Describe(engine, v)}");

    public static T? ToNullable<T>(JsEngine engine, JsValue v, Func<JsValue, T> convert) where T : struct =>
        engine.IsNullish(v) ? null : convert(v);

    public static T[] ToArray<T>(JsEngine engine, JsValue v, Func<JsValue, T> convert)
    {
        if (engine.IsNullish(v))
            return [];
        var length = (int)engine.GetLength(v);
        var result = new T[length];
        for (var i = 0; i < length; i++)
        {
            var item = engine.GetIndex(v, (uint)i);
            try { result[i] = convert(item); }
            finally { engine.Release(item); }
        }
        return result;
    }

    public static List<T> ToList<T>(JsEngine engine, JsValue v, Func<JsValue, T> convert) => [.. ToArray(engine, v, convert)];

    public static Dictionary<string, T> ToDictionary<T>(JsEngine engine, JsValue v, Func<JsValue, T> convert)
    {
        var result = new Dictionary<string, T>();
        if (engine.IsNullish(v))
            return result;
        foreach (var key in engine.GetKeys(v))
        {
            var item = engine.GetProperty(v, key);
            try { result[key] = convert(item); }
            finally { engine.Release(item); }
        }
        return result;
    }

    /// <summary>Rest arguments (a <c>params</c> parameter) from position <paramref name="start"/>.</summary>
    public static T[] Rest<T>(JsCall call, int start, Func<JsValue, T> convert)
    {
        if (call.Count <= start)
            return [];
        var result = new T[call.Count - start];
        for (var i = start; i < call.Count; i++)
            result[i - start] = convert(call.Args[i]);
        return result;
    }

    // ---- .NET -> JS ----

    public static JsValue From(JsEngine engine, string? v) => engine.From(v);
    public static JsValue From(JsEngine engine, bool v) => engine.From(v);
    public static JsValue From(JsEngine engine, char v) => engine.From(v.ToString());
    public static JsValue From(JsEngine engine, sbyte v) => engine.From((int)v);
    public static JsValue From(JsEngine engine, byte v) => engine.From((int)v);
    public static JsValue From(JsEngine engine, short v) => engine.From((int)v);
    public static JsValue From(JsEngine engine, ushort v) => engine.From((int)v);
    public static JsValue From(JsEngine engine, int v) => engine.From(v);
    public static JsValue From(JsEngine engine, uint v) => engine.From((long)v);
    public static JsValue From(JsEngine engine, long v) => engine.From(v);
    public static JsValue From(JsEngine engine, ulong v) => v <= long.MaxValue ? engine.From((long)v) : engine.From((double)v);
    public static JsValue From(JsEngine engine, float v) => engine.From((double)v);
    public static JsValue From(JsEngine engine, double v) => engine.From(v);
    public static JsValue From(JsEngine engine, decimal v) => engine.From((double)v);
    public static JsValue From(JsEngine engine, nint v) => engine.From((long)v);
    public static JsValue From(JsEngine engine, nuint v) => engine.From((long)v);
    public static JsValue From(JsEngine engine, byte[]? v) => engine.From(v);
    public static JsValue From(JsEngine engine, ReadOnlySpan<byte> v) => engine.From(v);
    public static JsValue From(JsEngine engine, DateTime v) => engine.From(v);
    public static JsValue From(JsEngine engine, DateTimeOffset v) => engine.From(v);
    public static JsValue From(JsEngine engine, TimeSpan v) => engine.From(v.TotalMilliseconds);
    public static JsValue From(JsEngine engine, Guid v) => engine.From(v.ToString());
    public static JsValue From(JsEngine engine, JsValue? v) => v is { } value ? engine.Retain(value) : engine.Retain(engine.Undefined);
    public static JsValue From(JsEngine engine, object? v) => engine.From(v);
    public static JsValue FromEnum<TEnum>(JsEngine engine, TEnum v) where TEnum : struct, Enum => engine.From(Convert.ToInt64(v, CultureInfo.InvariantCulture));
    public static JsValue FromNullable<T>(JsEngine engine, T? v, Func<JsEngine, T, JsValue> convert) where T : struct => v is null ? engine.Retain(engine.Null) : convert(engine, v.Value);
    public static JsValue FromEnumerable<T>(JsEngine engine, IEnumerable<T>? v, Func<JsEngine, T, JsValue> convert) => engine.FromArray(v, item => convert(engine, item));
    public static JsValue FromDictionary<T>(JsEngine engine, IEnumerable<KeyValuePair<string, T>>? v, Func<JsEngine, T, JsValue> convert)
    {
        if (v is null)
            return engine.Retain(engine.Null);
        var obj = engine.NewObject();
        try
        {
            foreach (var (key, value) in v)
            {
                var item = convert(engine, value);
                try { engine.SetProperty(obj, key, item); }
                finally { engine.Release(item); }
            }
            return obj;
        }
        catch
        {
            engine.Release(obj);
            throw;
        }
    }
    public static JsValue FromTask(JsEngine engine, Task v) => engine.FromTask(v);
    public static JsValue FromTask<T>(JsEngine engine, Task<T> v, Func<JsEngine, T, JsValue> convert) =>
        engine.FromValueTask(new ValueTask<T>(v), convert);
    public static JsValue FromTask(JsEngine engine, ValueTask v) => engine.FromValueTask(v);
    public static JsValue FromTask<T>(JsEngine engine, ValueTask<T> v, Func<JsEngine, T, JsValue> convert) =>
        engine.FromValueTask(v, convert);

    public static string Describe(JsEngine engine, JsValue v) => engine.TypeOf(v) switch
    {
        JsType.Object when engine.ToHostObject(v) is { } host => host.GetType().Name,
        JsType.Object when engine.IsArray(v) => "array",
        var t => t.ToString().ToLowerInvariant(),
    };

    public static JsTypeError NoOverload(string member, JsCall call)
    {
        var descriptions = new string[call.Count];
        for (var i = 0; i < call.Count; i++)
            descriptions[i] = Describe(call.Engine, call.Args[i]);
        var types = string.Join(", ", descriptions);
        return new JsTypeError($"no overload of {member} takes ({types})");
    }
}

/// <summary>Implemented by values that know how to become a JS value; honoured by <see cref="JsEngine.From(object?)"/>.</summary>
public interface IJsConvertible
{
    JsValue ToJs(JsEngine engine);
}

/// <summary>
/// A retained JS function callable from .NET, including from other threads: calls made on the
/// engine's thread run inline; calls from elsewhere are posted to the engine (fire-and-forget for
/// <see cref="Invoke"/>, blocking for <see cref="InvokeAndWait"/>).
/// </summary>
public sealed class JsCallback : IDisposable
{
    private readonly JsValueManaged _function;
    private JsEngine? _engine;

    public JsCallback(JsEngine engine, JsValue function)
    {
        if (!engine.IsFunction(function))
            throw new JsTypeError($"expected a function, got {Conv.Describe(engine, function)}");
        _engine = engine;
        _function = engine.Manage(function);
        try { engine.TrackCallback(this); }
        catch { _function.Dispose(); throw; }
    }

    public JsEngine Engine => Volatile.Read(ref _engine) ?? throw new ObjectDisposedException(nameof(JsCallback));

    private bool OnEngineThread => Environment.CurrentManagedThreadId == Engine.OwnerThread;

    /// <summary>Calls the function; off the engine thread the call is queued and the result discarded.</summary>
    public void Invoke(params object?[] args)
    {
        if (OnEngineThread)
        {
            using var scope = Engine.OpenScope();
            Engine.Call(_function.DangerousGetRaw(), null, args);
            return;
        }
        Engine.Post(() =>
        {
            if (Volatile.Read(ref _engine) is not { } engine) return;
            using var scope = engine.OpenScope();
            engine.Call(_function.DangerousGetRaw(), null, args);
        });
    }

    /// <summary>Calls the function and converts its result; off the engine thread this blocks until the engine runs it.</summary>
    public T InvokeAndWait<T>(Func<JsValue, T> convert, params object?[] args)
        => InvokeAndWait((_, value) => convert(value), args);

    /// <summary>Converts using the active engine without capturing it in a persistent delegate.</summary>
    public T InvokeAndWait<T>(Func<JsEngine, JsValue, T> convert, params object?[] args)
    {
        var engine = Engine;
        return engine.InvokeOnOwner(() =>
        {
            using var scope = engine.OpenScope();
            var result = engine.Call(_function.DangerousGetRaw(), null, args);
            return convert(engine, result);
        }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _engine, null);
        _function.Dispose();
    }
}

/// <summary>An <see cref="IProgress{T}"/> that forwards reports to a JS function on the engine thread.</summary>
public sealed class JsProgress<T>(JsCallback callback, Func<JsEngine, T, JsValue> convert) : IProgress<T>
{
    public void Report(T value)
    {
        var engine = callback.Engine;
        if (Environment.CurrentManagedThreadId == engine.OwnerThread)
        {
            using var scope = engine.OpenScope();
            var v = convert(engine, value);
            callback.Invoke(v);
            return;
        }
        engine.Post(() =>
        {
            using var scope = engine.OpenScope();
            var v = convert(engine, value);
            callback.Invoke(v);
        });
    }
}
