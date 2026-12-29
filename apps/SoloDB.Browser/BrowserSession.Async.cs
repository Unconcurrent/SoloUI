using QuickJS.Aot;
using SoloDatabase;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private readonly object _scriptLock = new();
        private CancellationTokenSource? _active;
        private int _pendingTransactions;

        internal void StopScript()
        {
            lock (_scriptLock)
            {
                _active?.Cancel();
            }
        }

        private JsValue? RunTransactionAsync(JsCall call)
        {
            long id = _engine.ToInt64(call.Arg(1));
            var database = ResolveDatabase(id);
            var handler = _engine.Root(call.Arg(0));
            var promise = _engine.NewPromise();
            _pendingTransactions++;
            _ = CompleteTransaction(database, id != 0, handler, promise, _active?.Token ?? default);
            return _engine.Retain(promise.Promise);
        }

        private async Task CompleteTransaction(ISoloDB database, bool nested, JsRoot handler, JsPromise promise, CancellationToken stop)
        {
            JsRoot? returned = null;
            Exception? failure = null;
            try
            {
                returned = await database.WithTransactionAsync<JsRoot>(context =>
                {
                    var result = new TaskCompletionSource<JsRoot>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _engine.Post(() => _ = InvokeAsync(context, handler, result, stop));
                    return result.Task;
                }).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { failure = error; }
            finally
            {
                _engine.Post(() =>
                {
                    using (handler)
                    using (returned)
                    using (promise)
                    {
                        _pendingTransactions--;
                        if (failure == null)
                        {
                            Print(nested ? "Nested operation completed. Outer transaction pending." : "Transaction committed.");
                            promise.Resolve(returned!.Value);
                        }
                        else
                        {
                            Print($"Async transaction failed. {failure.Message}");
                            promise.Reject(failure);
                        }
                    }
                });
            }
        }

        // SoloDB may resume on a pool thread. Only the engine thread may call JavaScript or touch the context table.
        private async Task InvokeAsync(ISoloDB context, JsRoot handler, TaskCompletionSource<JsRoot> result, CancellationToken stop)
        {
            long id = AddContext(context);
            try
            {
                ValueTask<JsRoot> pending;
                using (var scope = _engine.OpenScope())
                {
                    var value = _engine.Call(handler.Value, null, _engine.Eval($"__databaseProxy({id})"));
                    pending = _engine.Resolve(value, static (engine, item) => engine.Root(item), stop);
                }
                var answer = await pending.ConfigureAwait(false);
                _engine.Post(() => { _contexts.Remove(id); result.SetResult(answer); });
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _engine.Post(() => { _contexts.Remove(id); result.SetException(error); });
            }
        }
    }
}
