using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignLayoutProjection
{
    internal DesignMoveGeometry? Seal(IReadOnlyList<MoveProjectionParticipant> participants, float scale)
    {
        if (_placements.Count != participants.Count) { return null; }
        var bounds = new Dictionary<Control, Rectangle>(ReferenceEqualityComparer.Instance);
        var paint = new Dictionary<Control, DesignPaintCommand[]>(ReferenceEqualityComparer.Instance);
        foreach (var participant in participants)
        {
            if (!AddParticipant(participant, scale, bounds, paint)) { return null; }
        }
        if (_paint.Count != paint.Count) { return null; }
        var geometry = new DesignMoveGeometry();
        geometry.Update(bounds, localPaint: paint);
        return geometry;
    }

    private bool AddParticipant(MoveProjectionParticipant participant, float scale, Dictionary<Control, Rectangle> bounds,
        Dictionary<Control, DesignPaintCommand[]> paint)
    {
        var control = participant.Control;
        if (!_placements.TryGetValue(control, out var slot) || control.Parent is not { } parent) { return false; }
        var origin = bounds.TryGetValue(parent, out var placed) ? placed.Location : parent.PhysicalBounds.Location;
        if (!TryRound(slot, origin, scale, out var device) ||
            (long)device.X - participant.Bounds.X is < int.MinValue or > int.MaxValue ||
            (long)device.Y - participant.Bounds.Y is < int.MinValue or > int.MaxValue) { return false; }
        if (device.Size != participant.Bounds.Size &&
            control is not PaintBox && (control is not Panel || control.HasVisualComposition)) { return false; }
        if (control is PaintBox box)
        {
            if (!_paint.TryGetValue(box, out var commands) || !commands.TrueForAll(static command => IsFinite(command.Bounds)))
            {
                return false;
            }
            paint.Add(control, commands.ToArray());
        }
        bounds.Add(control, device);
        return true;
    }

    private static bool TryRound(RectangleF slot, Point origin, float scale, out Rectangle bounds)
    {
        bounds = default;
        if (!IsFinite(slot)) { return false; }
        var left = Edge(slot.X, 0, scale, origin.X);
        var top = Edge(slot.Y, 0, scale, origin.Y);
        var right = Edge(slot.X, slot.Width, scale, origin.X);
        var bottom = Edge(slot.Y, slot.Height, scale, origin.Y);
        if (left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue ||
            right - left > int.MaxValue || bottom - top > int.MaxValue) { return false; }
        bounds = Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
        return true;
    }

    private static double Edge(float position, float size, float scale, int origin) =>
        LayoutRounding.NearestPhysical(LayoutRounding.TranslatedEdge(position, size, scale, origin));

    private static bool IsFinite(RectangleF value) => float.IsFinite(value.X) && float.IsFinite(value.Y) &&
        value.Width >= 0 && value.Height >= 0 && float.IsFinite(value.Width) && float.IsFinite(value.Height) &&
        float.IsFinite(value.Right) && float.IsFinite(value.Bottom);
}
