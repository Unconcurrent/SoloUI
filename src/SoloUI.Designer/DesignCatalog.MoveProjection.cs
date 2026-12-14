using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private List<MoveProjectionClaim>? _moveProjections;

    internal void RegisterMoveProjection(Control owner, Control target, Control[] roots, Func<long> revision,
        Func<MoveProjectionRequest, MoveProjectionResult?> project)
    {
        (_moveProjections ??= []).Add(new(owner, target, roots.ToArray(), revision, project));
    }

    internal (bool Claimed, MoveProjectionClaim? Claim) FindMoveProjection(Window window, Control target)
    {
        MoveProjectionClaim? match = null;
        if (_moveProjections is null) { return default; }
        foreach (var claim in _moveProjections)
        {
            if (!ReferenceEquals(claim.Target, target) || claim.Owner.Window is { } attached && !ReferenceEquals(attached, window))
            { continue; }
            if (match is not null) { return (true, null); }
            match = claim;
        }
        return (match is not null, match);
    }
}

internal sealed record MoveProjectionClaim(Control Owner, Control Target, Control[] Roots,
    Func<long> ReadRevision, Func<MoveProjectionRequest, MoveProjectionResult?> Project);

internal readonly record struct MoveProjectionRequest(PointF Location, float Scale, bool RootArranges, Control? MeasureBoundary);

internal sealed class MoveProjectionResult
{
    private readonly Dictionary<Control, Rectangle> _bounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Control, Color> _fills = new(ReferenceEqualityComparer.Instance);

    internal void Place(Control control, Rectangle bounds) => _bounds.Add(control, bounds);

    internal void Fill(PaintBox control, Color color) => _fills.Add(control, color);

    internal DesignMoveGeometry? Seal(IReadOnlyList<MoveProjectionParticipant> participants, Control target)
    {
        if (_bounds.Count != participants.Count || !_bounds.ContainsKey(target)) { return null; }
        var affected = new Dictionary<Control, Rectangle>(ReferenceEqualityComparer.Instance);
        var fills = new Dictionary<Control, Color>(ReferenceEqualityComparer.Instance);
        foreach (var participant in participants)
        {
            var control = participant.Control;
            if (!_bounds.TryGetValue(control, out var bounds) || !Supports(control, participant.Bounds, bounds)) { return null; }
            bool hasFill = _fills.TryGetValue(control, out var fill);
            if ((control is PaintBox) != hasFill) { return null; }
            if (hasFill) { fills.Add(control, fill); }
            if (bounds != participant.Bounds || hasFill) { affected.Add(control, bounds); }
        }
        if (fills.Count != _fills.Count) { return null; }
        var geometry = new DesignMoveGeometry();
        geometry.Update(affected, fills);
        return geometry;
    }

    private static bool Supports(Control control, Rectangle previous, Rectangle bounds)
    {
        if (bounds.Width < 0 || bounds.Height < 0 || (long)bounds.X + bounds.Width > int.MaxValue
            || (long)bounds.Y + bounds.Height > int.MaxValue
            || (long)bounds.X - previous.X is < int.MinValue or > int.MaxValue
            || (long)bounds.Y - previous.Y is < int.MinValue or > int.MaxValue) { return false; }

        return bounds.Size == previous.Size || control is Panel && !control.HasVisualComposition;
    }
}
