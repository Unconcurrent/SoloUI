namespace SoloUI.Platform.X11;

// XI2 valuators give a running value and the distance for one scroll step.
internal sealed class X11ScrollAxis(ushort number, double increment, bool preferred)
{
    private double _sample;
    private uint _querySequence;
    private uint _cookedTime;
    private bool _hasSample;
    private bool _queryIsBaseline;
    private bool _usedCookedSample;

    internal ushort Number { get; } = number;
    internal bool Preferred { get; } = preferred;

    internal void Seed(double value, uint querySequence)
    {
        _sample = value;
        _querySequence = querySequence;
        _hasSample = true;
        _queryIsBaseline = true;
        _usedCookedSample = false;
    }

    internal float Update(double sample, uint sequence, uint time)
    {
        // A server snapshot may already include a queued event. It cannot
        // establish that event's previous value, so only actual legacy ticks
        // can describe that particular scroll.
        if (_queryIsBaseline && unchecked((int)(sequence - _querySequence)) < 0)
        {
            _usedCookedSample = false;
            return 0;
        }

        double delta = _hasSample ? (sample - _sample) / increment : 0;
        _usedCookedSample = _hasSample;
        _cookedTime = time;
        _sample = sample;
        _hasSample = true;
        _queryIsBaseline = false;
        return double.IsFinite(delta) && Math.Abs(delta) <= float.MaxValue ? (float)delta : 0;
    }

    internal void Reset()
    {
        _hasSample = false;
        _queryIsBaseline = false;
        _usedCookedSample = false;
    }

    internal bool SuppressesLegacy(uint timestamp) => _usedCookedSample && _cookedTime == timestamp;

    internal static double Fixed(int integer, uint fraction) => integer + fraction / 4294967296d;
}
