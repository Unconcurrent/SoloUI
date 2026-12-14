using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Text;

// The surface owns one selection gesture. The router still owns its threshold, capture and arbitration.
internal sealed partial class TextSelectionGesture(SurfaceTextSelection selection)
{
    private Press? _press;
    private (TextPosition Start, TextPosition End)? _unit;

    internal void Route(Control receiver, PointerRouteKind kind, PointerEventArgs args)
    {
        if (kind == PointerRouteKind.Down)
        {
            if (_press is not null || args.Handled || args.Button != PointerButton.Left) { return; }
            Begin(receiver, args);
            return;
        }

        if (_press is not { } started || receiver != started.Member.Control
            || started.Gesture != args.Gesture) { return; }
        if (_unit is null)
        {
            if (kind == PointerRouteKind.Up && args.Button == PointerButton.Left && _hold is { } hold)
            {
                var collapse = !args.Handled && IsCurrentHold(started, hold);
                Reset();
                if (collapse) { selection.Set(hold.Click, hold.Click); }
            }
            return;
        }

        if (kind == PointerRouteKind.Move && (args.Buttons & PointerButtons.Left) != 0)
        {
            Extend(started, args.WindowPosition);
            args.Handled = true;
        }
        else if (kind == PointerRouteKind.Up && args.Button == PointerButton.Left)
        {
            Extend(started, args.WindowPosition);
            args.Handled = true;
            Reset();
        }
    }

    internal bool OfferMove(TextSelectionMember member, PointerEventArgs args)
        => _press?.Member == member && Claim(args, extend: true);

    internal void CandidateEnded(TextSelectionMember member)
    {
        if (_unit is null && _press?.Member == member) { Reset(); }
    }

    internal void CaptureEnded(Control owner)
    {
        if ((_unit is not null || _hold is not null) && _press?.Member.Control == owner) { Reset(); }
    }

    internal void Retire() => Reset();

    internal void OrderChanged()
    {
        if (_press is { } press && (!selection.Order.Contains(press.Member) || press.Member.Scope != press.Scope))
        {
            Reset();
        }
    }

    internal void ApplyChange(TextChange change)
    {
        if (change.Rotation.HasValue && ReferenceEquals(_press?.Member.Source, change.Source))
        {
            Reset();
            return;
        }
        if (_unit is { } current)
        {
            _unit = (SurfaceTextSelection.Transform(current.Start, change), SurfaceTextSelection.Transform(current.End, change));
        }
    }

    private void Begin(Control receiver, PointerEventArgs args)
    {
        if (receiver.Surface is not { } surface || receiver.CompositionIfAny is not { } composition) { return; }
        selection.RebuildOrder(surface.Root);
        var parts = composition.Parts;
        for (int index = parts.Count - 1; index >= 0; index--)
        {
            if (parts[index].Part is not Visuals.Text part) { continue; }
            TextSelectionMember member = part.SelectionMember;
            if (!selection.Order.Contains(member) || member.Scope is not { } scope) { continue; }
            PointF local = args.GetPosition(receiver);
            HeldDrag? hold = null;
            bool fromAnchor = (args.Modifiers & KeyModifiers.Shift) != 0 && selection.AnchorIn(scope).HasValue;
            if (member.PlacesCaretOnPress)
            {
                if (!receiver.Focus() || !selection.Order.Contains(member)) { return; }
                if (!part.TryHit(local, out var caret, clamp: true) && member.Source.Length != 0) { return; }
                var position = new TextPosition(member, caret.Index, caret.Affinity);
                if (!fromAnchor) { hold = PrepareHold(surface, member, position, args); }
                if (member.Source.Length == 0 || (!fromAnchor && hold is null && args.ClickCount <= 1))
                { selection.Set(position, position); }
                if (member.Source.Length == 0) { args.Handled = true; return; }
            }
            else if (!part.TryHit(local, out _)) { continue; }

            StartPress(surface, member, scope, args, hold, fromAnchor);
            return;
        }
    }

    private void StartPress(SurfaceRoot surface, TextSelectionMember member, Control scope, PointerEventArgs args,
        HeldDrag? hold, bool fromAnchor)
    {
        _press = new(member, scope, args.Gesture, args.WindowPosition, member.Source.Revision, member.Control.Attachment,
            fromAnchor ? 1 : Math.Clamp(args.ClickCount, 1, 3));
        member.Gesture = this;
        if (!surface.Router.RegisterDragCandidate(member, args.Gesture)) { Reset(); return; }
        if (hold is { } held) { ArmHold(surface, held, args.Timestamp); }
        if (fromAnchor || args.ClickCount >= 2)
        {
            if (Claim(args, extend: false, fromAnchor)) { args.Handled = true; }
        }
        else if (member.PlacesCaretOnPress)
        {
            args.Handled = true;
        }
        else if (surface.FocusedControl == member.Control && selection.HasCaret)
        {
            selection.Clear();
        }
    }

    private bool Claim(PointerEventArgs args, bool extend, bool fromAnchor = false)
    {
        if (_press is not { } press || press.Gesture != args.Gesture || !IsLive(press)
            || press.Member.Control.Surface is not { } surface
            || !press.Member.Part.TryHit(ToLocal(press.Member.Control, press.Point), out TextHitTest hit,
                clamp: press.Member.PlacesCaretOnPress))
        {
            return false;
        }
        if (!surface.Router.ClaimDrag(press.Member, press.Gesture)) { return false; }
        CancelHeldDrag();
        if (!IsLive(press) || !press.Member.Control.Focus() || !IsLive(press))
        {
            Reset();
            return true;
        }

        var (start, end) = UnitAt(press.Member, hit, press.Count);
        // Recheck the scope after focus callbacks. Keep the original anchor during subsequent drag.
        if (fromAnchor && selection.AnchorIn(press.Scope) is { } anchor) { start = anchor; }
        _unit = (start, end);
        selection.Set(start, end);
        if (extend && _press == press) { Extend(press, args.WindowPosition); }
        return true;
    }

    private void Extend(Press press, PointF point)
    {
        if (_unit is not { } origin || press.Member.Scope != press.Scope) { return; }
        if (press.Member.Control.Surface is { } surface && HitText(surface, press.Scope, point) is { } hit)
        {
            ExtendTo(press, origin, hit.Member, hit.Hit);
            return;
        }

        TextSelectionMember? best = null;
        PointF nearestPoint = default;
        float distance = float.PositiveInfinity;
        for (int index = selection.Order.Count - 1; index >= 0; index--)
        {
            TextSelectionMember member = selection.Order[index];
            if (member.Scope != press.Scope || member.Source.Length == 0) { continue; }
            RectangleF clip = VisibleBounds(member);
            if (clip.Width <= 0 || clip.Height <= 0) { continue; }
            PointF inside = new(
                Math.Clamp(point.X, clip.Left, Math.Max(clip.Left, MathF.BitDecrement(clip.Right))),
                Math.Clamp(point.Y, clip.Top, Math.Max(clip.Top, MathF.BitDecrement(clip.Bottom))));
            float dx = point.X - inside.X;
            float dy = point.Y - inside.Y;
            float candidate = (dx * dx) + (dy * dy);
            if (candidate < distance) { best = member; nearestPoint = inside; distance = candidate; }
            if (candidate == 0) { break; }
        }

        if (best is not null && best.Part.TryHit(ToLocal(best.Control, nearestPoint), out var nearest, clamp: true))
        {
            ExtendTo(press, origin, best, nearest);
        }
    }

    private (TextSelectionMember Member, TextHitTest Hit)? HitText(SurfaceRoot surface, Control scope, PointF point)
    {
        for (Control? control = surface.Router.HitTest(point); control is not null; control = control.Parent)
        {
            if (control.CompositionIfAny is not { } composition) { continue; }
            for (int index = composition.Parts.Count - 1; index >= 0; index--)
            {
                if (composition.Parts[index].Part is Visuals.Text part && part.SelectionMember is { } member
                    && member.Scope == scope && selection.Order.Contains(member) && part.TryHit(ToLocal(control, point), out var hit))
                {
                    return (member, hit);
                }
            }
        }

        return null;
    }

    private void ExtendTo(Press press, (TextPosition Start, TextPosition End) origin, TextSelectionMember member, TextHitTest hit)
    {
        var (start, end) = UnitAt(member, hit, press.Count);
        if (press.Count == 1) { selection.Set(origin.Start, end); }
        else if (start.IsBefore(origin.Start)) { selection.Set(origin.End, start); }
        else { selection.Set(origin.Start, origin.End.IsBefore(end) ? end : origin.End); }
    }

    private bool IsLive(Press press) => _press == press && selection.Order.Contains(press.Member) && press.Member.Scope == press.Scope
        && press.Member.Control.CanTakeInput && press.Member.Control.Attachment == press.Attachment
        && press.Member.Source.Revision == press.Revision;

    private static (TextPosition Start, TextPosition End) UnitAt(TextSelectionMember member, TextHitTest hit, int count)
    {
        if (count == 1)
        {
            TextPosition point = new(member, hit.Index, hit.Affinity);
            return (point, point);
        }
        var (start, length) = count == 2 ? member.WordAt(hit.Index, hit.Affinity) : member.Part.VisualLineAt(hit.LineIndex);
        return (new(member, start, TextAffinity.Backward), new(member, start + length, TextAffinity.Forward));
    }

    private static PointF ToLocal(Control control, PointF surface)
        => new(surface.X - control.WindowOrigin.X, surface.Y - control.WindowOrigin.Y);

    private static RectangleF VisibleBounds(TextSelectionMember member)
    {
        RectangleF bounds = member.Part.Bounds;
        bounds.Offset(member.Control.WindowOrigin);
        for (Control? control = member.Control; control is not null; control = control.Parent)
        {
            bounds = RectangleF.Intersect(bounds, new RectangleF(control.WindowOrigin, control.Bounds.Size));
        }
        return bounds;
    }

    private void Reset()
    {
        if (_press is { } press) { press.Member.Gesture = null; }
        _unit = null;
        _press = null;
        CancelHeldDrag();
    }

    private readonly record struct Press(TextSelectionMember Member, Control Scope, int Gesture, PointF Point, long Revision,
        int Attachment, int Count);
}
