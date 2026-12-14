using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

internal sealed class MoveProjectionBasis
{
    private readonly Control _target;
    private readonly Control[] _roots;
    private readonly Func<long> _readRevision;
    private readonly DesignSurface _design;
    private readonly WindowHost _host;
    private readonly SizeF _windowOffer;
    private readonly float _scale;
    private readonly long _revision;
    private readonly MoveProjectionParticipant _owner;
    private readonly List<MoveProjectionParticipant> _scope = [];
    private readonly List<MoveProjectionParticipant> _clipOwners = [];

    internal IReadOnlyList<MoveProjectionParticipant> Scope => _scope;
    internal bool RootArranges { get; }
    internal Control? MeasureBoundary { get; }

    private MoveProjectionBasis(DesignSurface design, WindowHost host, Control owner, Control target, Control[] roots,
        Func<long> readRevision)
    {
        _design = design;
        _host = host;
        _target = target;
        _roots = roots;
        _readRevision = readRevision;
        _windowOffer = host.Configuration.Size;
        _scale = host.Configuration.Scale;
        _revision = readRevision();
        _owner = new(owner);
        MeasureBoundary = target.DesignMoveMeasureBoundary();
        RootArranges = WindowFrame.NeedsRootArrangement(design.Window, _windowOffer);
    }

    internal static MoveProjectionBasis? Capture(DesignSurface design, MoveProjectionClaim claim) =>
        Capture(design, claim.Owner, claim.Target, claim.Roots, claim.ReadRevision);

    internal static MoveProjectionBasis? Capture(DesignSurface design, Control owner, Control target, Control[] roots,
        Func<long> readRevision)
    {
        if (design.Window.Host is not { IsRetiring: false } host || !IsWithin(target, owner)) { return null; }

        var basis = new MoveProjectionBasis(design, host, owner, target, roots, readRevision);
        var seen = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        var clipOwners = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        foreach (var root in roots)
        {
            if (root is Window || !IsWithin(root, owner) || !basis.AddTree(root, seen)) { return null; }
            for (var parent = root.Parent; parent is not null && !ReferenceEquals(parent, owner); parent = parent.Parent)
            {
                if (clipOwners.Add(parent)) { basis._clipOwners.Add(new(parent)); }
            }
        }
        return seen.Contains(target) && basis.IsCurrent() ? basis : null;
    }

    private bool AddTree(Control control, HashSet<Control> seen)
    {
        if (!seen.Add(control) || !Eligible(control, _host)) { return false; }
        _scope.Add(new(control));
        foreach (var child in control.Children)
        {
            if (!AddTree(child, seen)) { return false; }
        }
        return true;
    }

    internal bool IsCurrent()
    {
        if (!ShowingIsCurrent() || !_owner.Matches()) { return false; }
        if (!ReferenceEquals(_target.DesignMoveMeasureBoundary(), MeasureBoundary) ||
            WindowFrame.NeedsRootArrangement(_design.Window, _windowOffer) != RootArranges) { return false; }
        foreach (var clipOwner in _clipOwners)
        {
            if (!clipOwner.Matches()) { return false; }
        }
        int index = 0;
        foreach (var root in _roots)
        {
            if (!MatchesTree(root, ref index)) { return false; }
        }
        return index == _scope.Count;
    }

    internal bool IsCurrentAfterWrite()
    {
        if (!ShowingIsCurrent() || !_owner.MatchesSettledRequests(_target) ||
            _host.Root.Root.IsLayoutDirty || _host.Root.Root.IsMeasureDirty) { return false; }
        foreach (var participant in _clipOwners)
        {
            if (!participant.MatchesSettledRequests(_target)) { return false; }
        }
        foreach (var participant in _scope)
        {
            if (!participant.MatchesSettledRequests(_target) || !Eligible(participant.Control, _host)) { return false; }
        }
        return true;
    }

    private bool ShowingIsCurrent() => ReferenceEquals(_design.Window.ActiveDesignSurface, _design) &&
        ReferenceEquals(_design.Window.Host, _host) && !_host.IsRetiring && _host.Configuration.Size == _windowOffer &&
        _host.Configuration.Scale == _scale && _readRevision() == _revision;

    private bool MatchesTree(Control control, ref int index)
    {
        if (index >= _scope.Count || !ReferenceEquals(control, _scope[index].Control) || !_scope[index++].Matches()
            || !Eligible(control, _host)) { return false; }
        foreach (var child in control.Children)
        {
            if (!MatchesTree(child, ref index)) { return false; }
        }
        return true;
    }

    private static bool Eligible(Control control, WindowHost host) =>
        ReferenceEquals(control.Surface, host.Root) && control.IsVisibleInTree && control.HasExactDesignMoveOrigin
        && (control is PaintBox box ? box.HasStockMovePaint : control.HasStockDesignMovePaint);

    private static bool IsWithin(Control control, Control owner)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(owner, current)) { return true; }
        }
        return false;
    }
}

internal readonly struct MoveProjectionParticipant(Control control)
{
    private readonly Control? _parent = control.Parent;
    private readonly int _attachment = control.Attachment;
    private readonly int _childrenRevision = control.PublicChildrenRevision;
    private readonly int? _siblingRevision = control.Parent?.PublicChildrenRevision;
    private readonly PointF _location = control.Location;
    private readonly Edges _anchor = control.Anchor;
    private readonly int _requestRevision = control.DesignResizeRequestRevision;
    private readonly SizeF _desired = control.DesiredSize;
    private readonly int _layoutInputs = control.DesignMoveLayoutInputRevision;
    private readonly (SizeF Available, RectangleF Slot, bool Exact) _offer = control.DesignMoveOffer;
    internal Control Control { get; } = control;
    internal Rectangle Bounds { get; } = control.PhysicalBounds;

    internal DesignLayoutParticipant ReadPublicState() => new(Control, Control.Bounds, Bounds, _offer.Available, _desired);

    internal bool MatchesMembership() =>
        ReferenceEquals(Control.Parent, _parent) && Control.Attachment == _attachment &&
        Control.PublicChildrenRevision == _childrenRevision && Control.Parent?.PublicChildrenRevision == _siblingRevision;

    internal bool MatchesSettledRequests(Control written) => MatchesMembership() && !Control.IsLayoutDirty && !Control.IsMeasureDirty &&
        (ReferenceEquals(Control, written) || Control.DesignResizeRequestRevision == _requestRevision && Control.Anchor == _anchor);

    internal bool Matches() => MatchesMembership() && Control.Location == _location && Control.PhysicalBounds == Bounds &&
        Control.DesignMoveOffer == _offer && Control.DesiredSize == _desired && Control.DesignMoveLayoutInputRevision == _layoutInputs;
}
