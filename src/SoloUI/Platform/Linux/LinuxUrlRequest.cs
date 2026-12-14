using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxUrlRequest(PortalOperation operation, LinuxWake wake, CancellationToken cancellationToken)
    : ILinuxPortalInteraction
{
    private readonly TaskCompletionSource<Result<Exception>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenRegistration _wakeup =
        cancellationToken.UnsafeRegister(static state =>
        {
            if (state is LinuxWake signal)
            {
                signal.Wake();
            }
        }, wake);

    public bool Finished { get; private set; }

    internal ValueTask<Result<Exception>> Completion => new(_completion.Task);

    public void Pump()
    {
        if (Finished)
        {
            return;
        }

        var pending = operation.Completion;
        if (pending.IsCompletedSuccessfully)
        {
            var result = pending.Result;
            if (result.IsSuccess)
            {
                result.Value.Dispose();
                Finish(default);
            }
            else
            {
                var error = result.Error;
                Finish(new(error is OperationCanceledException or PlatformException
                    ? error : new PlatformException("The desktop portal URL request failed.", error)));
            }
        }
        else if (cancellationToken.IsCancellationRequested)
        {
            operation.Cancel();
        }
    }

    public void Dispose()
    {
        if (!Finished)
        {
            End(new PlatformException("The URL service ended before completion."));
        }
    }

    public void End(PlatformException failure)
    {
        Pump();
        if (!Finished)
        {
            operation.Cancel();
            Finish(new(failure));
        }
    }

    private void Finish(Result<Exception> result)
    {
        Finished = true;
        _wakeup.Dispose();
        _completion.SetResult(result);
    }
}
