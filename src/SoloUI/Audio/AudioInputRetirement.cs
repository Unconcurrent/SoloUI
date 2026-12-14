namespace SoloUI.Audio;

// Each release retains its own faults while the player joins independently completing inputs.
internal sealed class AudioInputRetirement
{
    private static long _nextFailure;
    private readonly TaskCompletionSource _complete = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private List<Failure>? _failures;

    internal Task Completion => _complete.Task;
    internal void Complete() => _complete.SetResult();

    internal void Record(Exception error)
    {
        lock (_gate) { (_failures ??= []).Add(new(Interlocked.Increment(ref _nextFailure), error)); }
    }

    private void Collect(ref List<Failure>? ordered)
    {
        lock (_gate)
        {
            if (_failures is { } failures) { (ordered ??= []).AddRange(failures); }
        }
    }

    internal static void CollectOrdered(ReadOnlySpan<AudioInputRetirement> releases, ref CleanupFailures failures)
    {
        List<Failure>? ordered = null;
        foreach (var release in releases) { release.Collect(ref ordered); }
        if (ordered is null) { return; }
        ordered.Sort(static (left, right) => left.Order.CompareTo(right.Order));
        foreach (var failure in ordered) { failures.Add(failure.Error); }
    }

    internal void ThrowIfFailed()
    {
        var failures = default(CleanupFailures);
        lock (_gate)
        {
            if (_failures is not { } errors) { return; }
            foreach (var error in errors) { failures.Add(error.Error); }
        }
        failures.ThrowIfAny();
    }

    private readonly record struct Failure(long Order, Exception Error);
}
