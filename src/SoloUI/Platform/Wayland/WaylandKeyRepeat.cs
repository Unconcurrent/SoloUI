namespace SoloUI.Platform.Wayland;

// The seat uses the platform clock and includes Deadline in its native poll.
// A late loop delivers one repeat and skips missed intervals, never a burst.
internal sealed class WaylandKeyRepeat(TimeProvider time)
{
    private int _rate;
    private int _delay;
    private uint _key;
    private bool _active;

    internal long Deadline { get; private set; } = long.MaxValue;

    internal void Configure(int rate, int delay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        ArgumentOutOfRangeException.ThrowIfNegative(delay);
        _rate = rate;
        _delay = delay;
        Cancel();
    }

    internal void Pressed(uint key, bool repeatable)
    {
        if (_rate > 0 && repeatable)
        {
            _key = key;
            _active = true;
            Deadline = Add(time.GetTimestamp(), ((Int128)_delay * time.TimestampFrequency + 999) / 1000);
        }
    }

    internal void Released(uint key)
    {
        if (_active && _key == key)
        {
            Cancel();
        }
    }

    internal void Cancel()
    {
        _active = false;
        Deadline = long.MaxValue;
    }

    internal bool TryTake(out uint key)
    {
        key = 0;
        long now = time.GetTimestamp();
        if (!_active || Deadline == long.MaxValue || now < Deadline)
        {
            return false;
        }

        key = _key;
        long interval = Math.Max(1, time.TimestampFrequency / _rate);
        Int128 periods = ((Int128)now - Deadline) / interval + 1;
        Deadline = Add(Deadline, periods * interval);
        return true;
    }

    private static long Add(long timestamp, Int128 duration) => (long)Int128.Min(long.MaxValue, (Int128)timestamp + duration);
}
