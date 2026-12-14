using System.Drawing;

namespace SoloUI.Input;

/// <summary>Direct touch gestures a control can own.</summary>
[Flags]
public enum TouchGestures
{
    /// <summary>The control leaves direct touch routing to its ancestors.</summary>
    None = 0,
    /// <summary>A press and release within the contact slop and original target.</summary>
    Tap = 1,
    /// <summary>A captured contact whose position can control immediate manipulation.</summary>
    Drag = 2,
    /// <summary>A contact that has crossed the movement threshold.</summary>
    Pan = 4,
    /// <summary>Two contacts sharing a zoom owner.</summary>
    Pinch = 8,
    /// <summary>A stationary contact that has reached the hold threshold.</summary>
    Hold = 16,
    /// <summary>Magnification recognized by the platform, such as a trackpad pinch.</summary>
    Magnify = 32,
}

/// <summary>The current phase of a direct touch gesture.</summary>
public enum TouchGesturePhase
{
    /// <summary>The gesture has acquired its current owner.</summary>
    Started,
    /// <summary>The owner received new geometry.</summary>
    Updated,
    /// <summary>The gesture ended with a matching release.</summary>
    Completed,
    /// <summary>The gesture was retired without completion.</summary>
    Cancelled,
}

/// <summary>Geometry and lifetime of the gesture delivered to its owning control.</summary>
/// <param name="Kind">The single gesture being delivered.</param>
/// <param name="Phase">The current gesture phase.</param>
/// <param name="ContactId">The first contact's identity in this showing.</param>
/// <param name="PartnerId">The second contact's identity for pinch, or zero.</param>
/// <param name="Start">The starting contact position or pinch midpoint, in surface coordinates.</param>
/// <param name="Position">The current contact position or pinch midpoint, in surface coordinates.</param>
/// <param name="Delta">Movement since the last update, in logical units.</param>
/// <param name="Scale">Pinch distance relative to the start, or one for a single contact.</param>
public readonly record struct TouchGesture(TouchGestures Kind, TouchGesturePhase Phase, long ContactId, long PartnerId,
    PointF Start, PointF Position, PointF Delta, float Scale);
