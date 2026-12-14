namespace SoloUI.Platform.Linux;

// Native input time is uint milliseconds with an undefined epoch. Anchor once
// to the platform clock, then retain native intervals even across a queued burst.
internal sealed class LinuxEventClock(TimeProvider time)
{
    private const long _period = 1L << 32;
    private bool _started;
    private uint _previous;
    private long _origin;
    private long _previousArrival;
    private Int128 _elapsedMilliseconds;

    internal TimeProvider Time { get; } = time;

    internal long Timestamp(uint milliseconds)
    {
        long now = Time.GetTimestamp();
        if (!_started)
        {
            _started = true;
            _previous = milliseconds;
            _origin = now;
            _previousArrival = now;
            return now;
        }

        Int128 delta = unchecked((int)(milliseconds - _previous));
        Int128 arrivalGap = ((Int128)now - _previousArrival) * 1000 / Time.TimestampFrequency;
        if (arrivalGap >= _period / 2)
        {
            // After a very long input-free interval, use elapsed framework time
            // to choose the nearest wrapping epoch, never per-event timestamps.
            delta += ((arrivalGap - delta + (_period / 2)) / _period) * _period;
        }

        _elapsedMilliseconds += delta;
        _previous = milliseconds;
        _previousArrival = now;
        Int128 timestamp = _origin + (_elapsedMilliseconds * Time.TimestampFrequency / 1000);
        return (long)Int128.Clamp(timestamp, long.MinValue, long.MaxValue);
    }
}
