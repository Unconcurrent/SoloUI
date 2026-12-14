using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// One cold service operation. Only the owning UI loop reads or changes it.
[SupportedOSPlatform("linux")]
internal sealed class DbusCall(DbusMessage request, long sendAfter, long deadline, Action<DbusMessage>? readReply)
{
    private readonly TaskCompletionSource<Result<DbusMessage, Exception>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal DbusMessage? Request { get; private set; } = request;

    internal uint Serial { get; set; }

    internal long SendAfter { get; } = sendAfter;

    internal long Deadline { get; } = deadline;

    internal bool IsCancellationRequested { get; private set; }

    // Successful replies transfer ownership to the awaiter. Signals remain borrowed.
    internal ValueTask<Result<DbusMessage, Exception>> Completion => new(_completion.Task);

    // Framework state that subsequent bus messages depend on is committed before publishing the async result.
    // The reply remains borrowed during this callback. Application handlers are still queued.
    internal void ReadReply(DbusMessage reply) => readReply?.Invoke(reply);

    internal void Cancel() => IsCancellationRequested = true;

    internal void ReleaseRequest()
    {
        Request?.Dispose();
        Request = null;
    }

    internal void Complete(Result<DbusMessage, Exception> result)
    {
        ReleaseRequest();
        _completion.SetResult(result);
    }
}

// Preserve the protocol error name as structured data rather than parsing a message.
internal sealed class DbusRemoteException(string name, string? detail) : Exception("The desktop bus returned " + name + ": " + detail)
{
    internal string Name { get; } = name;

    internal string? Detail { get; } = detail;
}
