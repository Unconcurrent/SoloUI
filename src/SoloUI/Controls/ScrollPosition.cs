namespace SoloUI.Controls;

// Keep the rounding residue of each accepted logical addition alongside its absolute position.
internal struct ScrollPosition
{
    private double _residue;

    internal double Value { get; private set; }

    internal double SubtractFrom(double value) => (value - Value) - _residue;

    internal void Set(double value, double maximum)
    {
        Value = Math.Clamp(value, 0, maximum);
        _residue = 0;
    }

    internal bool Clamp(double maximum)
    {
        if (SubtractFrom(maximum) >= 0) { return false; }
        Set(maximum, maximum);
        return true;
    }

    internal double Move(double delta, double maximum)
    {
        if (delta == 0) { return 0; }
        double toStart = SubtractFrom(0);
        double toEnd = SubtractFrom(maximum);
        if (delta <= toStart)
        {
            Set(0, maximum);
            return toStart;
        }
        if (delta >= toEnd)
        {
            Set(maximum, maximum);
            return toEnd;
        }

        double increment = delta + _residue;
        if (increment == _residue) { return 0; }
        double position = Value + increment;
        double carried = position - Value;
        _residue = (Value - (position - carried)) + (increment - carried);
        Value = position;
        return delta;
    }

    internal long Pixels(float scale)
    {
        double physical = Value * scale;
        double rounded = LayoutRounding.NearestPhysical(physical);
        if (rounded >= long.MaxValue) { return long.MaxValue; }

        double error = Math.FusedMultiplyAdd(Value, scale, -physical) + (_residue * scale);
        long whole = (long)rounded;
        long adjustment = (long)LayoutRounding.NearestPhysical((physical - rounded) + error);
        if (adjustment > 0 && whole > long.MaxValue - adjustment) { return long.MaxValue; }
        return Math.Max(0, whole + adjustment);
    }
}
