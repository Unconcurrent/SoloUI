using SoloUI.Platform;

namespace SoloUI;

public sealed partial class Application
{
    internal ValueTask<bool> RouteNativeAction(WindowHost host, InputOrigin origin, Func<ValueTask<bool>> action)
    {
        ThrowIfNotOwningThread();
        var router = host.Root.Router;
        var request = new InputRouter.NativeActionRequest(action);
        var completion = router.RouteNativeAction(origin, request);
        if (completion.IsCompletedSuccessfully)
        {
            completion.GetAwaiter().GetResult();
            return new(request.Result);
        }
        int route = router.StartedRoute;
        if (router.IsCurrent(route)) { host.SuspendedRoute = route; }
        return FinishNativeActionAsync(host, completion, route, request);
    }

    private async ValueTask<bool> FinishNativeActionAsync(WindowHost host, ValueTask completion, int route,
        InputRouter.NativeActionRequest request)
    {
        await ResumeAfterAsync(host, completion, route);
        return request.Result;
    }
}
