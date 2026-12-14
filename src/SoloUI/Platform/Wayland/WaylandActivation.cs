using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandActivation : IWaylandEvents, IDisposable
{
    private readonly WaylandWindowAdapter _target;
    private readonly WaylandProxy _token;
    private readonly TaskCompletionSource<Result<PlatformException>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private WaylandActivation(WaylandWindowAdapter target)
    {
        _target = target;
        _token = new(target.Platform.Desktop.Connection, this);
        var time = target.Platform.Time;
        Deadline = (long)Int128.Min(long.MaxValue, (Int128)time.GetTimestamp() + (Int128)time.TimestampFrequency * 3);
    }

    internal long Deadline { get; }
    internal ValueTask<Result<PlatformException>> Completion => new(_completion.Task);

    internal static Result<WaylandActivation, PlatformException> Create(
        WaylandWindowAdapter target, WaylandSurfaceAdapter source, WaylandSeat seat, uint serial)
    {
        var desktop = target.Platform.Desktop;
        var request = new WaylandActivation(target);
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = 0;
        nint token = desktop.Activation.Create((uint)XdgActivationV1Request.GetActivationToken,
            desktop.Connection.Protocols.XdgActivationTokenV1, arguments[..1], 1);
        if (token == 0)
        {
            request.Dispose();
            return new(new PlatformException("The compositor could not allocate an activation token."));
        }

        request._token.Bind(token);
        arguments[0].Pointer = 0;
        arguments[0].Unsigned = serial;
        arguments[1].Pointer = seat.Proxy.Handle;
        request._token.Send((uint)XdgActivationTokenV1Request.SetSerial, arguments);
        arguments[0].Pointer = source.Surface.Handle;
        request._token.Send((uint)XdgActivationTokenV1Request.SetSurface, arguments[..1]);
        request._token.Send((uint)XdgActivationTokenV1Request.Commit, []);
        return new(request);
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (opcode != (uint)XdgActivationTokenV1Event.Done) { return; }
        nint token = arguments[0].Pointer;
        var issued = token != 0 && *(byte*)token != 0
            ? _target.IssueActivationToken(token)
            : new Result<PlatformException>(new PlatformException("The compositor returned an empty activation token."));
        Finish(issued);
    }

    internal void Expire() => Finish(new(new PlatformException("The compositor did not return an activation token.")));

    public void Dispose() => Finish(new(new PlatformException("The window showing ended before activation could be issued.")));

    private void Finish(Result<PlatformException> outcome)
    {
        _target.RetireActivation(this);
        _token.Destroy((uint)XdgActivationTokenV1Request.Destroy);
        _token.Dispose();
        _completion.TrySetResult(outcome);
    }
}
