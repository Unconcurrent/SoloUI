using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

/// <content>Click counting for pointer presses (section 7).</content>
internal sealed partial class InputRouter
{
    private PointerButton _clickButton;
    private int _clickCount;
    private long _clickTimestamp;
    private PointF _clickPosition;

    // The count each button's current press reported, by PointerButton value, so its release reports the same one even
    // after the sequence for later presses ended.
    private readonly int[] _pressCounts = new int[6];

    // Section 7 click counting: a press of the same button within the double-click time and distance of the previous one
    // counts on; anything else starts again at 1.
    private int CountClick(PointerInput input)
    {
        var (time, distance) = ClickLimits();
        var elapsed = input.Timestamp - _clickTimestamp;
        var successive = _clickCount > 0 && input.Button == _clickButton && elapsed >= 0 && elapsed <= time
            && Near(input.Position, _clickPosition, distance);

        // Edge case: the count saturates instead of overflowing.
        _clickCount = successive ? (_clickCount == int.MaxValue ? int.MaxValue : _clickCount + 1) : 1;
        _clickButton = input.Button;
        _clickTimestamp = input.Timestamp;
        _clickPosition = input.Position;
        PressCount(input.Button) = _clickCount;
        return _clickCount;
    }

    // A release reports its own press's count, then forgets it; a release without a recorded press reports 0.
    private int ReleaseCount(PointerButton button)
    {
        ref var count = ref PressCount(button);
        var released = count;
        count = 0;
        return released;
    }

    private ref int PressCount(PointerButton button) => ref _pressCounts[Math.Clamp((int)button, 0, _pressCounts.Length - 1)];

    // Moving beyond the double-click distance from the last press ends its click sequence; a combined move counts every
    // position it carries, so going away and back before input is drained still ends it.
    private void ForgetClicksAfterMove(PointF position, ReadOnlySpan<PointF> intermediate)
    {
        if (_clickCount == 0)
        {
            return;
        }

        var distance = ClickLimits().Distance;
        var away = !Near(position, _clickPosition, distance);
        for (var index = 0; !away && index < intermediate.Length; index++)
        {
            away = !Near(intermediate[index], _clickPosition, distance);
        }

        if (away)
        {
            _clickCount = 0;
        }
    }

    // Ends the sequence for later presses; presses already reported keep their counts for their releases.
    private void ForgetClicks() => _clickCount = 0;

    // The surface is gone, and with it every press and release still to come.
    private void ForgetPresses()
    {
        _clickCount = 0;
        Array.Clear(_pressCounts);
    }

    private (long Time, float Distance) ClickLimits()
    {
        if (_surface.Host?.Application.PlatformIfAny is not { } platform)
        {
            return (0, 0);
        }

        var ticks = platform.DoubleClickTime.TotalSeconds * platform.Time.TimestampFrequency;
        return (ticks >= long.MaxValue ? long.MaxValue : (long)ticks, platform.DoubleClickDistance);
    }

    private static bool Near(PointF a, PointF b, float distance)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return (dx * dx) + (dy * dy) <= distance * distance;
    }
}
