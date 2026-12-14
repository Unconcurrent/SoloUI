namespace SoloUI;

internal struct ScrollMomentum
{
    internal static readonly TimeSpan SampleWindow = TimeSpan.FromMilliseconds(200);
    internal static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1d / 60);

    private const double _decayPerSecond = 2;
    private const double _slowDecayPerSecond = 1;
    private const double _slowSpeed = 400;
    private const double _minimumSpeed = 12;
    private const double _maximumSpeed = 60_000;
    private const float _travelStart = 64;
    private const float _travelFull = 384;
    private const double _maxDecayStretch = 0.75;
    private const double _earlySeconds = 0.5;

    private long _timestamp;
    private float _distance, _travel;
    private double _intervalSeconds, _velocity, _earlyRemaining, _stretch;
    private bool _released;

    internal readonly bool IsReleased => _released;
    internal readonly bool IsMoving => _released && Math.Abs(_velocity) >= _minimumSpeed;

    internal void Sample(TimeProvider time, long timestamp, float distance, float travel)
    {
        double elapsed = time.GetElapsedTime(_timestamp, timestamp).TotalSeconds;
        bool continues = _distance != 0 && Math.Sign(distance) == Math.Sign(_distance);
        bool recent = continues && elapsed >= 0 && elapsed <= SampleWindow.TotalSeconds;
        _travel = Math.Min(_travelFull, (recent ? _travel : 0) + Math.Abs(travel));

        _distance = continues && elapsed == 0 ? _distance + distance : distance;
        if (!continues || elapsed != 0) { _intervalSeconds = recent ? elapsed : 0; }
        _velocity = _intervalSeconds == 0 ? 0 : Math.Clamp(_distance / _intervalSeconds, -_maximumSpeed, _maximumSpeed);
        _timestamp = timestamp;
        _released = false;
    }

    internal bool Release(TimeProvider time, long timestamp, bool directTouch)
    {
        var age = time.GetElapsedTime(_timestamp, timestamp);
        if (_distance == 0 || age < TimeSpan.Zero || age > SampleWindow)
        {
            this = default;
            return false;
        }

        BeginRelease(directTouch);
        return true;
    }

    // Pixel-wheel APIs with no finger-up event supply a release estimate from the last input samples.
    internal void Release(double speed, float travel)
    {
        this = default;
        _velocity = Math.Clamp(speed, -_maximumSpeed, _maximumSpeed);
        _travel = Math.Min(_travelFull, Math.Abs(travel));
        BeginRelease(directTouch: false);
    }

    private void BeginRelease(bool directTouch)
    {
        float ramp = Math.Max(0, (_travel - _travelStart) / (_travelFull - _travelStart));
        double strength = ramp * ramp * (3 - 2 * ramp);
        // Direct touch had no short-gesture tail. Blend in release speed as travel qualifies.
        if (directTouch) { _velocity *= strength; }
        _stretch = 1 + _maxDecayStretch * strength;
        _earlyRemaining = _stretch > 1 ? _earlySeconds : 0;
        _released = true;
    }

    internal float Next(double seconds)
    {
        if (_earlyRemaining <= 0) { return (float)AdvanceCurve(seconds); }

        // Rescale both time and distance to keep the instantaneous release speed continuous.
        double early = Math.Min(seconds, _earlyRemaining);
        _earlyRemaining -= early;
        double distance = AdvanceCurve(early / _stretch) * _stretch;
        if (early < seconds) { distance += AdvanceCurve(seconds - early); }
        return (float)distance;
    }

    private double AdvanceCurve(double seconds)
    {
        double speed = Math.Abs(_velocity);
        if (speed <= _slowSpeed) { return Advance(seconds, _slowDecayPerSecond); }

        double fastDuration = Math.Min(seconds, Math.Log(speed / _slowSpeed) / _decayPerSecond);
        double distance = Advance(fastDuration, _decayPerSecond);
        if (fastDuration < seconds) { distance += Advance(seconds - fastDuration, _slowDecayPerSecond); }
        return distance;
    }

    private double Advance(double seconds, double decay)
    {
        double next = _velocity * Math.Exp(-decay * seconds);
        double distance = (_velocity - next) / decay;
        _velocity = next;
        return distance;
    }
}

internal struct ScrollMomentumAxis
{
    private ScrollMomentum _motion;

    internal InputRouter.ScrollRecipient Recipient { get; private set; }
    internal readonly bool IsReleased => _motion.IsReleased;
    internal readonly bool IsMoving => _motion.IsMoving;

    internal void Sample(TimeProvider time, long timestamp, InputRouter.ScrollRecipient recipient, float distance, float travel)
    {
        if (recipient.Owner is null || distance == 0)
        {
            this = default;
            return;
        }

        if (recipient != Recipient) { _motion = default; }
        Recipient = recipient;
        _motion.Sample(time, timestamp, distance, travel);
    }

    internal void Release(TimeProvider time, long timestamp, bool directTouch = false)
    {
        if (!_motion.Release(time, timestamp, directTouch)) { this = default; }
    }

    internal float Next(double seconds) => _motion.Next(seconds);
}
