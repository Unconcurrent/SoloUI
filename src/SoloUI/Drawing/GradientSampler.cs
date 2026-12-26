namespace SoloUI.Drawing;

internal readonly struct GradientSampler
{
    private readonly double _startX;
    private readonly double _startY;
    private readonly double _stepX;
    private readonly double _stepY;
    private readonly uint _first;
    private readonly uint _last;
    private readonly bool _constant;

    internal GradientSampler(in LinearGradient gradient, PhysicalPoint origin, float scale)
    {
        _first = PixelOperations.Premultiply(gradient.StartColor);
        _last = PixelOperations.Premultiply(gradient.EndColor);
        _startX = origin.AddX((double)gradient.Start.X * scale);
        _startY = origin.AddY((double)gradient.Start.Y * scale);
        double dx = ((double)gradient.End.X - gradient.Start.X) * scale;
        double dy = ((double)gradient.End.Y - gradient.Start.Y) * scale;
        double lengthSquared = (dx * dx) + (dy * dy);
        _constant = lengthSquared == 0;
        _stepX = _constant ? 0 : dx / lengthSquared;
        _stepY = _constant ? 0 : dy / lengthSquared;
        int changes = 0;
        for (int bit = 0; bit < 32; bit += 8)
        {
            changes += Math.Abs((int)(_first >> bit & 255) - (int)(_last >> bit & 255));
        }
        LongRuns = changes * Math.Abs(_stepX) <= 1.0 / 8;
    }

    internal bool IsTransparent => ((_first | _last) >> 24) == 0;
    internal bool ConstantAcrossRow => _stepX == 0;
    internal bool LongRuns { get; }
    internal uint RowStartColor => _stepX > 0 ? _first : _last;
    internal uint RowEndColor => _stepX > 0 ? _last : _first;

    private double Position(int x, int y) => ((x + 0.5) - _startX) * _stepX + ((y + 0.5) - _startY) * _stepY;

    // Each rounded channel is monotone. Its next half-integer bounds the run of identical pixels.
    // Verify the far endpoint with the original interpolation, including its exact tie breaking.
    internal int RunLength(int x, int y, int limit, uint color)
    {
        uint from = RowStartColor, to = RowEndColor;
        if (color == to) { return limit; }
        double next = 1;
        for (int bit = 0; bit < 32; bit += 8)
        {
            int a = (int)(from >> bit & 255), b = (int)(to >> bit & 255), c = (int)(color >> bit & 255);
            if (c == b || a == b) { continue; }
            next = Math.Min(next, (Math.Abs(c - a) + 0.5) / Math.Abs(b - a));
        }
        double t = Position(x, y);
        double distance = (next - (_stepX > 0 ? t : 1 - t)) / Math.Abs(_stepX);
        if (!(distance > 1)) { return 1; }
        int length = (int)Math.Min(Math.Ceiling(distance), limit);
        while (length > 1 && At(x + length - 1, y) != color) { length--; }
        return length;
    }

    internal uint At(int x, int y)
    {
        if (_constant) { return _last; }
        double t = Math.Clamp(Position(x, y), 0, 1);
        if (t == 0) { return _first; }
        if (t == 1) { return _last; }
        return Mix(_first & 255, _last & 255, t)
            | (Mix((_first >> 8) & 255, (_last >> 8) & 255, t) << 8)
            | (Mix((_first >> 16) & 255, (_last >> 16) & 255, t) << 16)
            | (Mix(_first >> 24, _last >> 24, t) << 24);
    }

    private static uint Mix(uint from, uint to, double t) => (uint)(from + (((double)to - from) * t) + 0.5);
}
