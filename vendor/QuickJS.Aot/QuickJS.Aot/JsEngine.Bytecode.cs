using QuickJS.Aot.Native;

namespace QuickJS.Aot;

public sealed unsafe partial class JsEngine
{
    /// <summary>Compiles, without executing, JavaScript to wrapper-encoded QuickJS bytecode.</summary>
    public byte[] Compile(string code, string? fileName = null, bool module = false)
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var source = Utf8.Z(code);
        var name = Utf8.Z(fileName ?? "<bytecode>");
        var flags = (module ? Qjs.EvalTypeModule : Qjs.EvalTypeGlobal) | (Options.Strict ? Qjs.EvalFlagStrict : 0);
        fixed (byte* s = source)
        fixed (byte* f = name)
        {
            var bytes = Qjs.qjs_compile(Context, s, (nuint)(source.Length - 1), f, flags, out var length);
            if (bytes is null) throw TakeException();
            try { return new ReadOnlySpan<byte>(bytes, checked((int)length)).ToArray(); }
            finally { Qjs.qjs_free_buffer(Context, bytes); }
        }
    }

    /// <summary>Executes trusted wrapper-encoded QuickJS bytecode and returns a scope-owned raw value.
    /// No wrapper version checks are performed. The input is borrowed only during this call.</summary>
    public JsValue EvalBytecode(ReadOnlySpan<byte> bytecode)
    {
        EnterJavaScript();
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        fixed (byte* bytes = bytecode)
        {
            QjsValue result;
            if (Qjs.qjs_eval_bytecode(Context, bytes, (nuint)bytecode.Length, &result) < 0)
                throw TakeException();
            return RegisterValue(result, owned: true);
        }
    }

    /// <summary>Executes trusted bytecode and converts its immediate or promised result on the engine thread.</summary>
    public ValueTask<T> Execute<T>(ReadOnlySpan<byte> bytecode, Func<JsEngine, JsValue, T> convert,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(convert);
        cancellationToken.ThrowIfCancellationRequested();
        using var scope = OpenScope();
        return AwaitAndConvert(EvalBytecode(bytecode), convert, cancellationToken);
    }

    public ValueTask<object?> Execute(ReadOnlySpan<byte> bytecode, CancellationToken cancellationToken = default) =>
        Execute(bytecode, static (engine, value) => engine.ToObject(value), cancellationToken);
}
