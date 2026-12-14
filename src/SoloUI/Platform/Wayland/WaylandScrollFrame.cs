using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

// One native pointer frame. Detents and logical vectors are distinct authorities;
// value120 is a detent fraction, never a lines-per-notch setting.
internal sealed class WaylandScrollFrame(float linesPerNotch = 3)
{
    private const uint _wheel = 0;
    internal const uint Finger = 1;
    private const uint _continuous = 2;
    private const uint _wheelTilt = 3;
    private const float _fingerDisplacementGain = 2;

    internal float LinesPerNotch { get; set; } = linesPerNotch;

    private Axis _vertical;
    private Axis _horizontal;

    internal uint Source { get; set; } = uint.MaxValue;

    internal long Timestamp { get; private set; }

    internal bool HasTimestamp { get; private set; }
    internal WheelAxes Motion { get; private set; }
    internal WheelAxes Stop { get; private set; }
    internal long StopTimestamp { get; private set; }

    internal void AddAxis(uint axis, float amount, long timestamp)
    {
        if (axis > 1)
        {
            return;
        }

        ref Axis target = ref GetAxis(axis);
        target.Pixels += amount;
        if (amount != 0) { Motion |= axis == 0 ? WheelAxes.Vertical : WheelAxes.Horizontal; }
        Timestamp = timestamp;
        HasTimestamp = true;
    }

    internal void AddDiscrete(uint axis, int steps)
    {
        if (axis <= 1)
        {
            ref Axis target = ref GetAxis(axis);
            target.Discrete += steps;
            target.HasDiscrete = true;
        }
    }

    internal void AddValue120(uint axis, int value)
    {
        if (axis <= 1)
        {
            ref Axis target = ref GetAxis(axis);
            target.Value120 += value;
            target.HasValue120 = true;
        }
    }

    internal void StopAxis(uint axis, long timestamp)
    {
        if (axis > 1) { return; }
        Stop |= axis == 0 ? WheelAxes.Vertical : WheelAxes.Horizontal;
        StopTimestamp = timestamp;
    }

    internal (float X, float Y) Delta(WheelUnit unit) =>
        (Amount(_horizontal, unit), Amount(_vertical, unit));

    internal bool TryCreateInput(PointF position, WheelUnit unit, KeyModifiers modifiers, out WheelInput input)
    {
        var delta = Delta(unit);
        if (delta is (0, 0))
        {
            input = default;
            return false;
        }

        // Finger describes contact with a touch surface, without identifying the hardware as a trackpad.
        var kind = Source is _wheel or _wheelTilt ? PointerDeviceKind.Mouse : PointerDeviceKind.Unknown;
        float gain = Source == Finger && unit == WheelUnit.Pixels ? _fingerDisplacementGain : 1;
        input = new(position, delta.X * gain, delta.Y * gain, unit, modifiers, Timestamp, InputOrigin.None, kind);
        return true;
    }

    internal void Clear()
    {
        _vertical = default;
        _horizontal = default;
        Source = uint.MaxValue;
        Timestamp = 0;
        HasTimestamp = false;
        Motion = WheelAxes.None;
        Stop = WheelAxes.None;
        StopTimestamp = 0;
    }

    private ref Axis GetAxis(uint axis)
    {
        if (axis == 0)
        {
            return ref _vertical;
        }

        return ref _horizontal;
    }

    private float Amount(in Axis axis, WheelUnit unit)
    {
        bool lines = Source is not (Finger or _continuous) && (axis.HasValue120 || axis.HasDiscrete);
        if (unit == WheelUnit.Lines)
        {
            return lines ? (axis.HasValue120 ? axis.Value120 / 120f : axis.Discrete) * LinesPerNotch : 0;
        }

        return lines ? 0 : axis.Pixels;
    }

    private struct Axis
    {
        internal float Pixels;
        internal float Discrete;
        internal float Value120;
        internal bool HasDiscrete;
        internal bool HasValue120;
    }
}
