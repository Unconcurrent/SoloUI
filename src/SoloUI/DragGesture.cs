using System.Drawing;

namespace SoloUI;

/// <summary>What a pointer event did to a <see cref="DragGesture"/>.</summary>
internal enum DragStep
{
    /// <summary>Nothing changed for the drag: no press, or a move still within the threshold.</summary>
    None,

    /// <summary>The pointer moved past the drag threshold; the drag starts at this event.</summary>
    Started,

    /// <summary>The drag follows the pointer.</summary>
    Moved,

    /// <summary>A release ended a started drag, which takes effect.</summary>
    Completed,

    /// <summary>A release ended a press that never became a drag, an ordinary press release.</summary>
    Released,
}

/// <summary>
/// The shared drag behaviour (section 7): a press becomes a drag once the pointer moves past the system drag threshold,
/// then follows the pointer until release, Escape or the end of capture. Components reorder their own parts from it, with
/// no system session, and a control dragging data out starts its session from the same start.
/// </summary>
internal sealed class DragGesture
{
    private PointF _origin;

    /// <summary>Gets whether a press is being tracked, started as a drag or not.</summary>
    public bool IsPressed { get; private set; }

    /// <summary>Gets whether the press has become a drag.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>Gets where the press started, in the coordinates the component passes.</summary>
    public PointF Origin => _origin;

    /// <summary>Starts tracking a press at <paramref name="position"/>; a press during another simply restarts it.</summary>
    public void Press(PointF position)
    {
        _origin = position;
        IsPressed = true;
        IsDragging = false;
    }

    /// <summary>Follows a move; <paramref name="threshold"/> is the system drag threshold in the same units.</summary>
    /// <returns><see cref="DragStep.Started"/> once past the threshold, then <see cref="DragStep.Moved"/>.</returns>
    public DragStep Move(PointF position, float threshold)
    {
        if (!IsPressed)
        {
            return DragStep.None;
        }

        if (IsDragging)
        {
            return DragStep.Moved;
        }

        // Edge case: a move exactly at the threshold does not start; a zero or negative threshold starts on any movement.
        var dx = position.X - _origin.X;
        var dy = position.Y - _origin.Y;
        var limit = MathF.Max(0, threshold);
        if ((dx * dx) + (dy * dy) <= limit * limit)
        {
            return DragStep.None;
        }

        IsDragging = true;
        return DragStep.Started;
    }

    /// <summary>Ends the press at a release.</summary>
    /// <returns><see cref="DragStep.Completed"/> for a started drag, <see cref="DragStep.Released"/> otherwise.</returns>
    public DragStep Release()
    {
        if (!IsPressed)
        {
            return DragStep.None;
        }

        var completed = IsDragging;
        IsPressed = false;
        IsDragging = false;
        return completed ? DragStep.Completed : DragStep.Released;
    }

    /// <summary>Ends the press without effect, for Escape, capture loss or cancellation.</summary>
    /// <returns>Whether a started drag was cancelled, so the component restores what it moved.</returns>
    public bool Cancel()
    {
        var wasDragging = IsDragging;
        IsPressed = false;
        IsDragging = false;
        return wasDragging;
    }
}
