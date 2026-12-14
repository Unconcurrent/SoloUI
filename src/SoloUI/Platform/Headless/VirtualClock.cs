namespace SoloUI.Platform.Headless;

/// <summary>A clock that moves only when told, so tests control time exactly and never sleep.</summary>
/// <remarks>One timestamp tick is one microsecond. Wall-clock time starts at a fixed instant and moves with the timestamps.</remarks>
internal sealed class VirtualClock : TimeProvider
{
    private static DateTimeOffset Epoch => new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private long _timestamp;

    /// <inheritdoc/>
    public override long TimestampFrequency => 1_000_000;

    /// <inheritdoc/>
    public override long GetTimestamp() => _timestamp;

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => Epoch.AddTicks(_timestamp * (TimeSpan.TicksPerSecond / TimestampFrequency));

    /// <summary>Moves the clock forward by <paramref name="duration"/>.</summary>
    /// <param name="duration">How far to move; never negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative.</exception>
    public void Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        AdvanceTo(checked(_timestamp + (duration.Ticks / (TimeSpan.TicksPerSecond / TimestampFrequency))));
    }

    /// <summary>Moves the clock to <paramref name="timestamp"/> when that is later; an earlier value changes nothing.</summary>
    /// <param name="timestamp">The target timestamp.</param>
    public void AdvanceTo(long timestamp)
    {
        if (timestamp > _timestamp)
        {
            _timestamp = timestamp;
        }
    }
}
