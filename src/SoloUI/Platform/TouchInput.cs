using System.Drawing;

namespace SoloUI.Platform;

internal enum TouchInputKind { Down, Move, Up, Cancel, HoldElapsed, MagnifyStart, MagnifyUpdate, MagnifyEnd, MagnifyCancel }

// Native IDs can be recycled after an up. The router gives every admitted down a fresh showing-relative identity.
internal readonly record struct TouchKey(long Device, long Id);

internal readonly record struct TouchInput(TouchInputKind Kind, TouchKey Key, PointF Position, long Timestamp, InputOrigin Origin,
    float Magnification = 0, Point? ScreenPixel = null);

internal interface IWindowTouchInteraction
{
    void Move(in TouchInput input);
}
