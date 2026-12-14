using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacWebViewSession
{
    private static readonly nint _blockClass = LoadBlockClass();
    private static readonly Descriptor* _descriptor = CreateDescriptor();

    public ValueTask<Result<string?, WebViewException>> ExecuteScriptAsync(string source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_disposed) { return ScriptFailed(WebViewFailure.Detached, "The web view was disposed."); }
        if (cancellationToken.IsCancellationRequested) { return ScriptFailed(WebViewFailure.Cancelled, "The request was cancelled."); }
        if (_blockClass == 0) { return ScriptFailed(WebViewFailure.ProviderFailure, "The block runtime is unavailable."); }

        // Completed calls leave the list here, on the UI thread; a completion can come from a token's own thread.
        _scripts.RemoveAll(static finished => finished.Task.Task.IsCompleted);
        var call = new ScriptCall(cancellationToken);
        _scripts.Add(call);
        using var pool = new MacAutoreleasePool();
        var block = new Literal
        {
            Class = _blockClass,
            Flags = 1 << 25,
            Invoke = &Completed,
            Descriptor = _descriptor,
            State = GCHandle.ToIntPtr(GCHandle.Alloc(call)),
        };
        try
        {
            using var script = new MacString(source);
            // WebKit copies the escaping completion block before this call returns.
            Send(_webView, Selector("evaluateJavaScript:completionHandler:"), script.Handle, (nint)(&block));
        }
        finally { call.ReleaseBlock(block.State); }
        return new(call.Task.Task);
    }

    private static ValueTask<Result<string?, WebViewException>> ScriptFailed(WebViewFailure reason, string message) =>
        new(new Result<string?, WebViewException>(new WebViewException(reason, message)));

    private void CancelScripts()
    {
        var calls = _scripts.ToArray();
        _scripts.Clear();
        foreach (var call in calls) { call.Cancel(); }
    }

    [UnmanagedCallersOnly]
    private static void Completed(Literal* block, nint value, nint error)
    {
        if (GCHandle.FromIntPtr(block->State).Target is not ScriptCall call) { return; }
        if (error != 0)
        {
            string message = Text(Get(error, Selector("localizedDescription"))) ?? "The script failed.";
            call.Complete(new(new WebViewException(WebViewFailure.ProviderFailure, message)));
            return;
        }
        call.Complete(new(Describe(value)));
    }

    // Strings stay as they are; numbers and other values use their Foundation description.
    private static string? Describe(nint value)
    {
        if (value == 0 || value == Get(Class("NSNull"), Selector("null"))) { return null; }
        return Text(value) ?? Text(Get(value, Selector("description")));
    }

    [UnmanagedCallersOnly]
    private static void Copy(Literal* destination, Literal* source)
    {
        if (GCHandle.FromIntPtr(source->State).Target is ScriptCall call) { call.RetainBlock(); }
    }

    [UnmanagedCallersOnly]
    private static void Dispose(Literal* block)
    {
        if (GCHandle.FromIntPtr(block->State).Target is ScriptCall call) { call.ReleaseBlock(block->State); }
    }

    private static nint LoadBlockClass() =>
        NativeLibrary.TryLoad("/usr/lib/libSystem.B.dylib", out nint module)
        && NativeLibrary.TryGetExport(module, "_NSConcreteStackBlock", out nint type) ? type : 0;

    private static Descriptor* CreateDescriptor()
    {
        var descriptor = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor));
        descriptor->Size = (nuint)sizeof(Literal);
        descriptor->Copy = &Copy;
        descriptor->Dispose = &Dispose;
        return descriptor;
    }

    // Completes once: with WebKit's answer, or as cancelled when the token fires or the session ends. Only the result is
    // touched here, because a token can fire on another thread.
    private sealed class ScriptCall
    {
        private readonly CancellationTokenRegistration _registration;
        private int _references = 1;

        internal ScriptCall(CancellationToken cancellationToken)
        {
            _registration = cancellationToken.Register(static state => (state as ScriptCall)?.Cancel(), this);
        }

        internal TaskCompletionSource<Result<string?, WebViewException>> Task { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Complete(Result<string?, WebViewException> result)
        {
            if (!Task.TrySetResult(result)) { return; }
            _registration.Dispose();
        }

        internal void Cancel() => Complete(new(new WebViewException(WebViewFailure.Cancelled, "The script call was cancelled.")));

        internal void RetainBlock() => Interlocked.Increment(ref _references);

        internal void ReleaseBlock(nint handle)
        {
            if (Interlocked.Decrement(ref _references) != 0) { return; }
            GCHandle.FromIntPtr(handle).Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Literal
    {
        public nint Class;
        public int Flags;
        public int Reserved;
        public delegate* unmanaged<Literal*, nint, nint, void> Invoke;
        public Descriptor* Descriptor;
        public nint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        public nuint Reserved;
        public nuint Size;
        public delegate* unmanaged<Literal*, Literal*, void> Copy;
        public delegate* unmanaged<Literal*, void> Dispose;
    }
}
