using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal sealed partial class WpeWebView
{
    private static readonly ConcurrentDictionary<nint, ScriptCall> _pendingScripts = new();
    private static long _nextScript;
    private readonly HashSet<ScriptCall> _scripts = [];

    public ValueTask<Result<string?, WebViewException>> ExecuteScriptAsync(string source, CancellationToken cancellationToken) =>
        RunScript(source, world: null, cancellationToken);

    private unsafe ValueTask<Result<string?, WebViewException>> RunScript(string source, string? world, CancellationToken cancellationToken)
    {
        if (_closed || cancellationToken.IsCancellationRequested) { return new(new Result<string?, WebViewException>(Cancelled())); }
        var call = new ScriptCall(this, runtime, cancellationToken);
        _scripts.Add(call);
        if (!_pendingScripts.TryAdd(call.Token, call))
        {
            throw new InvalidOperationException("The WebKit script callback is already registered.");
        }
        runtime.ScriptStarted(_web);
        WpeNative.Evaluate(_web, source, -1, world, 0, call.Cancellable,
            (nint)(delegate* unmanaged<nint, nint, nint, void>)&ScriptCompleted, call.Token);
        return new(call.Completion.Task);
    }

    private async ValueTask ResolveTabExit(TabIntent intent, bool mainDocument)
    {
        if (!IsCurrentTab(intent)) { return; }
        if (!mainDocument)
        {
            // Crossing from an iframe into another page element can blur the iframe while the WebView keeps focus.
            var focused = await RunScript("document.hasFocus()", _inputWorld, default);
            if (!focused.IsSuccess || focused.Value != "false" || !IsCurrentTab(intent)) { return; }
        }
        _ = site.MoveFocusOutside(intent.Attachment,
            intent.Backward ? WebViewFocusDirection.Backward : WebViewFocusDirection.Forward);
    }

    private bool IsCurrentTab(TabIntent intent) => !_closed && _focused && intent.KeyIntent == _keyIntent
        && _placement.Attachment == intent.Attachment && _inputDocument == intent.Document && site.AcceptsNativeInput(intent.Attachment);

    private void CancelScripts()
    {
        foreach (var call in _scripts)
        {
            call.Abandon();
        }
        _scripts.Clear();
    }

    [UnmanagedCallersOnly]
    private static void ScriptCompleted(nint web, nint result, nint data)
    {
        if (!_pendingScripts.TryRemove(data, out var call)) { return; }
        var owner = call.Owner;
        try
        {
            nint value = WpeNative.FinishEvaluation(web, result, out nint error);
            string? failure = WpeGObject.TakeError(error);
            if (owner is null)
            {
                if (value != 0) { WpeGObject.Unref(value); }
                return;
            }
            if (value == 0) { call.Completion.TrySetResult(new(Failure(failure ?? "WPE could not evaluate the script."))); return; }
            try
            {
                nint text = WpeNative.IsUndefined(value) != 0 ? 0 : WpeNative.ToJson(value, 0);
                try { call.Completion.TrySetResult(new(WpeGObject.Text(text))); }
                finally { WpeGObject.Free(text); }
            }
            finally { WpeGObject.Unref(value); }
        }
        catch (Exception error) when (owner is null || owner.HaveReported(error)) { call.Completion.TrySetException(error); }
        finally
        {
            owner?._scripts.Remove(call);
            call.ReleaseCancellation();
            call.Runtime.ScriptFinished(web);
        }
    }

    private sealed class ScriptCall
    {
        private readonly CancellationTokenRegistration _registration;
        private bool _released;

        internal ScriptCall(WpeWebView owner, WpeWebRuntime runtime, CancellationToken cancellationToken)
        {
            Owner = owner;
            Runtime = runtime;
            _registration = cancellationToken.UnsafeRegister(static state => ((ScriptCall?)state)?.Cancel(), this);
        }

        internal nint Token { get; } = checked((nint)Interlocked.Increment(ref _nextScript));
        internal WpeWebView? Owner { get; private set; }
        internal WpeWebRuntime Runtime { get; }
        internal nint Cancellable { get; } = WpeGObject.NewCancellation();
        internal TaskCompletionSource<Result<string?, WebViewException>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Cancel()
        {
            Completion.TrySetResult(new(Cancelled()));
            WpeGObject.Cancel(Cancellable);
        }

        internal void Abandon()
        {
            Owner = null;
            Cancel();
            ReleaseCancellation();
        }

        internal void ReleaseCancellation()
        {
            if (_released) { return; }
            _released = true;
            _registration.Dispose();
            WpeGObject.Unref(Cancellable);
        }
    }
}
