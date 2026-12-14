using System.Drawing;

namespace SoloUI.Input;

/// <summary>Describes a wheel or touchpad scroll.</summary>
public sealed class WheelEventArgs : RoutedInputEventArgs
{
    internal WheelEventArgs()
    {
    }

    /// <summary>Gets the pointer position in the window's logical coordinates.</summary>
    public PointF WindowPosition { get; private set; }

    /// <summary>Gets the originating device, if known. The kind stays the same as the wheel event bubbles.</summary>
    public PointerDeviceKind DeviceKind { get; private set; }

    /// <summary>
    /// Gets the horizontal amount still to scroll in <see cref="Unit"/>, positive toward the right end of the content.
    /// </summary>
    public float DeltaX { get; private set; }

    /// <summary>
    /// Gets the vertical amount still to scroll in <see cref="Unit"/>, positive toward the bottom of the content.
    /// </summary>
    public float DeltaY { get; private set; }

    /// <summary>Gets the unit of both deltas. It stays the same while the wheel event bubbles.</summary>
    public WheelUnit Unit { get; private set; }

    /// <summary>Gets whether the amounts are in logical pixels.</summary>
    public bool IsPrecise => Unit == WheelUnit.Pixels;

    /// <summary>Gets whether this movement continues a released gesture. It carries no native input authority.</summary>
    public bool IsInertial { get; private set; }

    internal (float X, float Y) Scrolled { get; private set; }

    internal float UnitSize(float line, float page) => Unit switch
    {
        WheelUnit.Pixels => 1,
        WheelUnit.Pages => page,
        _ => line,
    };

    internal void Reset(in Platform.WheelInput input)
    {
        Handled = false;
        WindowPosition = input.Position;
        DeltaX = input.DeltaX;
        DeltaY = input.DeltaY;
        Unit = input.Unit;
        IsInertial = input.IsInertial;
        Scrolled = default;
        Modifiers = input.Modifiers;
        Timestamp = input.Timestamp;
        DeviceKind = input.DeviceKind;
    }

    internal void ConsumeScroll(float remainingX, float remainingY)
    {
        Scrolled = (Scrolled.X + (DeltaX - remainingX), Scrolled.Y + (DeltaY - remainingY));
        Consume(remainingX, remainingY);
    }

    /// <summary>Leaves the amounts a scroller did not consume; the event is handled once nothing remains.</summary>
    internal void Consume(float remainingX, float remainingY)
    {
        DeltaX = remainingX;
        DeltaY = remainingY;
        if (remainingX == 0 && remainingY == 0)
        {
            Handled = true;
        }
    }
}
