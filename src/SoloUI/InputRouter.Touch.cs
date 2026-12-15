using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private const float _touchSlop = 8;
    private Dictionary<TouchKey, Contact>? _contacts;
    private long _nextContactId;
    private InputOrigin _touchOrigin;
    private bool _deliveringTouch;

    private sealed class Contact(TouchInput down, long id, TouchTarget hit, bool panOnly = false)
    {
        internal readonly TouchInput Down = down;
        internal readonly long Id = id;
        internal readonly TouchTarget Hit = hit;
        internal readonly bool PanOnly = panOnly;
        internal PointF Position = down.Position;
        internal TouchTarget Owner;
        internal TouchTarget Pan;
        internal TouchTarget Hold;
        internal TouchTarget Lift;
        internal long HoldDue;
        internal TouchGestures Gesture;
        internal Pinch? Group;
        internal bool GroupEnded;
        internal DesignSurface? Designer;
        internal DesignPointerGesture? DesignLease;
        internal bool DesignActive;
        internal DesignPan? DesignPan;
        internal NativeChromeTouch? Chrome;
    }

    private readonly record struct TouchTarget(Control? Control, int Attachment)
    {
        internal TouchTarget(Control control) : this(control, control.Attachment) { }
    }

    private sealed class Pinch(Contact first, Contact second, TouchTarget owner)
    {
        internal readonly Contact First = first;
        internal readonly Contact Second = second;
        internal readonly TouchTarget Owner = owner;
        internal readonly PointF Start = Midpoint(first.Position, second.Position);
        internal readonly float Distance = Math.Max(1, DistanceBetween(first.Position, second.Position));
        internal PointF Last = Midpoint(first.Position, second.Position);
    }

    private void RouteTouch(in TouchInput input)
    {
        if (input.Kind >= TouchInputKind.MagnifyStart)
        {
            _touchPanMomentum?.Cancel();
            RouteMagnify(in input);
            return;
        }
        if (input.Kind == TouchInputKind.HoldElapsed)
        {
            DeliverDueHolds(input.Timestamp);
            return;
        }
        if (_lifted is { } lifted && (input.Kind == TouchInputKind.Down || lifted.Key == input.Key))
        {
            if (input.Kind == TouchInputKind.Down) { CancelLiftedTouch(); }
            else
            {
                RouteLiftedTouch(lifted, in input);
                return;
            }
        }
        if (input.Kind == TouchInputKind.Down)
        {
            CancelScrollMomentum();
            BeginTouch(in input);
        }
        else if (_contacts?.GetValueOrDefault(input.Key) is { } contact)
        {
            if (input.Kind == TouchInputKind.Move)
            {
                if (contact.Chrome is { } chrome) { MoveChromeTouch(contact, chrome, in input); }
                else { MoveTouch(contact, input.Position, input.Timestamp); }
            }
            else if (input.Kind == TouchInputKind.Up) { EndTouch(contact, input.Position, completed: true, input.Timestamp); }
            else { EndTouch(contact, contact.Position, completed: false); }
        }
    }

    private void BeginTouch(in TouchInput input)
    {
        _contacts ??= [];
        if (_contacts.GetValueOrDefault(input.Key) is { } old) { EndTouch(old, old.Position, completed: false); }
        DismissPopupsForPress(TouchHit(input.Position), DesignerView()?.ToContent(input.Position) ?? input.Position, PointerButton.Left);
        if (TouchHit(input.Position) is not { } hit) { return; }
        if (!hit.IsEnabledInTree)
        {
            BeginTouchOverDisabledControl(in input, hit);
            return;
        }

        var contact = new Contact(input, ++_nextContactId, new(hit));
        _contacts.Add(input.Key, contact);
        if (_surface.Owner.ActiveDesignSurface is { } designer)
        {
            bool allowsControls = designer.AcceptsControlInput?.Invoke(hit) == true ||
                _surface.Root is Popup popup && designer.AllowsTouchControls?.Invoke(popup) == true;
            if (!Tracked(contact)) { return; }
            if (!allowsControls)
            {
                BeginDesignTouch(contact, designer);
                return;
            }
        }
        contact.Chrome = FindTouchChrome(hit, input.Position);
        if (contact.Chrome is not null) { return; }
        var partner = FindPinchPartner(contact, out var owner);
        if (partner is not null)
        {
            StartPinch(partner, contact, owner);
            return;
        }

        contact.Pan = TouchOwner(hit, TouchGestures.Pan, input.Position);
        contact.Owner = TouchOwner(hit, TouchGestures.Tap | TouchGestures.Drag, input.Position);
        if (contact.Owner.Control is { } control)
        {
            contact.Gesture = (GesturesAt(control, input.Position) & TouchGestures.Drag) != 0 ? TouchGestures.Drag : TouchGestures.Tap;
            EmitSingle(contact, TouchGesturePhase.Started, PointF.Empty);
        }
        if (Tracked(contact) && contact.Gesture != TouchGestures.Drag) { ArmTouchHold(contact, hit); }
    }

    private void BeginTouchOverDisabledControl(in TouchInput input, Control hit)
    {
        if (_contacts is not { } contacts || _surface.Owner.ActiveDesignSurface is not null) { return; }
        var pan = TouchOwner(hit, TouchGestures.Pan, input.Position);
        if (pan.Control is null) { return; }
        contacts.Add(input.Key, new(input, ++_nextContactId, new(hit), panOnly: true) { Pan = pan });
    }

    private Contact? FindPinchPartner(Contact contact, out TouchTarget owner)
    {
        owner = default;
        if (_contacts is not { } contacts) { return null; }
        for (var current = contact.Hit.Control; current is not null; current = current.Parent)
        {
            if (!CanReceive(current) || (GesturesAt(current, contact.Position) & TouchGestures.Pinch) == 0) { continue; }
            Contact? first = null;
            foreach (var other in contacts.Values)
            {
                if (other.Id >= contact.Id || other.PanOnly || other.Group is not null || other.GroupEnded || other.Chrome is not null ||
                    other.Down.Key.Device != contact.Down.Key.Device ||
                    other.Hit.Control is not { } hit || !Live(other.Hit) || !IsInside(hit, current) ||
                    (GesturesAt(current, other.Position) & TouchGestures.Pinch) == 0)
                {
                    continue;
                }
                if (first is null || other.Id < first.Id) { first = other; }
            }
            if (first is not null)
            {
                owner = new(current);
                return first;
            }
        }
        return null;
    }

    private void StartPinch(Contact first, Contact second, TouchTarget owner)
    {
        first.Pan = default;
        first.Hold = default;
        first.Lift = default;
        StopSingle(first, TouchGesturePhase.Cancelled);
        if (!Tracked(first) || !Tracked(second) || !Live(owner)) { return; }
        var group = new Pinch(first, second, owner);
        first.Group = second.Group = group;
        EmitPinch(group, TouchGesturePhase.Started);
    }

    private void MoveTouch(Contact contact, PointF position, long timestamp)
    {
        var delta = Difference(position, contact.Position);
        contact.Position = position;
        if (contact.Designer is not null)
        {
            if (contact.DesignPan is { } designPan) { MoveDesignPan(designPan); }
            else { DeliverDesignTouch(contact, TouchGesturePhase.Updated, delta); }
            return;
        }
        if (contact.Group is { } group)
        {
            EmitPinch(group, TouchGesturePhase.Updated);
            return;
        }

        if (contact.Gesture == TouchGestures.Pan)
        {
            RoutePan(contact, delta, timestamp);
            return;
        }
        if (contact.Gesture is TouchGestures.Drag or TouchGestures.Hold)
        {
            EmitSingle(contact, TouchGesturePhase.Updated, delta);
            return;
        }
        if (WithinSlop(contact)) { return; }
        contact.Hold = default;
        contact.Lift = default;
        var pan = contact.Pan;
        contact.Pan = default;
        StopSingle(contact, TouchGesturePhase.Cancelled);
        if (!Tracked(contact) || !Live(pan)) { return; }
        contact.Owner = pan;
        contact.Gesture = TouchGestures.Pan;
        EmitSingle(contact, TouchGesturePhase.Started, PointF.Empty);
        if (Tracked(contact)) { RoutePan(contact, Difference(position, contact.Down.Position), timestamp); }
    }

    private void RoutePan(Contact contact, PointF delta, long timestamp)
    {
        EmitSingle(contact, TouchGesturePhase.Updated, delta);
        var requested = new PointF(-delta.X, -delta.Y);
        var amount = requested;
        var first = default(PanConsumption);
        Control? panOwner = null;
        for (var current = contact.Owner.Control; current is not null && amount != PointF.Empty; current = current.Parent)
        {
            if (!Tracked(contact) || !CanReceive(current)) { break; }
            if (current.SupportsTouchPanMomentum) { panOwner ??= current; }
            var before = amount;
            amount = current.ConsumeTouchPan(amount);
            first.Observe(current, Difference(before, amount));
        }
        if (amount != PointF.Empty && _contacts is { Count: 1 } && Tracked(contact) && _surface.Host?.Native is IScrollChain chain)
        {
            var before = amount;
            amount = chain.ContinuePan(amount);
            if (panOwner is not null) { first.Observe(panOwner, Difference(before, amount)); }
        }
        if (_contacts is { Count: 1 } && Tracked(contact) && _surface.Host is { } host &&
            (_touchPanMomentum is not null || first.HasEligibleRecipient))
        {
            _touchPanMomentum ??= new(this);
            _touchPanMomentum.Observe(host, contact.Id, timestamp, requested, Difference(requested, amount), first);
        }
    }

    private void EndTouch(Contact contact, PointF position, bool completed, long timestamp = 0)
    {
        if (_contacts is not { } contacts || !Tracked(contact)) { return; }
        contacts.Remove(contact.Down.Key);
        contact.Position = position;
        if (contact.Designer is not null)
        {
            if (contact.DesignPan is { } designPan) { designPan.First.DesignPan = designPan.Second.DesignPan = null; }
            SettleDesignTouch(contact, completed);
            return;
        }
        if (contact.Group is { } group)
        {
            group.First.Group = group.Second.Group = null;
            group.First.GroupEnded = group.Second.GroupEnded = true;
            EmitPinch(group, completed && Live(group.Owner) ? TouchGesturePhase.Completed : TouchGesturePhase.Cancelled);
            return;
        }
        bool matchesTap = contact.Gesture != TouchGestures.Tap ||
            (WithinSlop(contact) && contact.Owner.Control is { } owner &&
                TouchHit(position) is { IsEnabledInTree: true } hit && IsInside(hit, owner));
        bool accepted = completed && matchesTap && Live(contact.Owner);
        bool scrollPan = contact.Gesture == TouchGestures.Pan;
        StopSingle(contact, accepted ? TouchGesturePhase.Completed : TouchGesturePhase.Cancelled);
        if (scrollPan) { _touchPanMomentum?.End(contact.Id, timestamp, accepted && contacts.Count == 0); }
    }

    private bool Tracked(Contact contact) => ReferenceEquals(_contacts?.GetValueOrDefault(contact.Down.Key), contact);

    private Control? TouchHit(PointF position) =>
        _surface.AcceptsInput
            ? HitTest(_surface.Root, PhysicalPoint(DesignerView()?.ToContent(position) ?? position), touch: true) : null;

    private CleanupFailures RetireTouches(Control? root, bool onlyInvalid = false)
    {
        var failures = default(CleanupFailures);
        if (root is null && !onlyInvalid)
        {
            _designerMagnify = null;
            // The pointer route that carries a lifted finger is retired with the rest of the surface's input.
            _lifted = null;
        }
        if (_magnifyOwner.Control is { } magnify &&
            (onlyInvalid ? !Live(_magnifyOwner) : root is null || IsInside(magnify, root)))
        {
            failures.Capture(this, static router => router.EndMagnify(TouchGesturePhase.Cancelled));
        }
        if (_contacts is not { Count: > 0 }) { return failures; }

        foreach (var contact in _contacts.Values.ToArray())
        {
            if (!Retires(contact, root, onlyInvalid)) { continue; }
            failures.Capture((Router: this, Contact: contact), static state =>
                state.Router.EndTouch(state.Contact, state.Contact.Position, completed: false));
        }
        return failures;
    }

    private bool Retires(Contact contact, Control? root, bool onlyInvalid)
    {
        if (onlyInvalid)
        {
            return !LiveHit(contact) || Retired(contact.Group?.Owner ?? contact.Owner) ||
                Retired(contact.Pan) || Retired(contact.Hold) || Retired(contact.Lift);
        }
        return root is null || Contains(contact.Hit, root) || Contains(contact.Group?.Owner ?? contact.Owner, root) ||
            Contains(contact.Pan, root) || Contains(contact.Hold, root) || Contains(contact.Lift, root);
    }

    private bool Retired(TouchTarget target) => target.Control is not null && !Live(target);

    private static bool Contains(TouchTarget target, Control root) => target.Control is { } control && IsInside(control, root);

    private bool Live(TouchTarget target) =>
        target.Control is { } control && control.Attachment == target.Attachment && CanReceive(control);

    private bool LiveHit(Contact contact) => contact.PanOnly
        ? contact.Hit.Control is { IsVisibleInTree: true } hit && hit.Surface == _surface &&
            hit.Attachment == contact.Hit.Attachment && _surface.AcceptsInput
        : Live(contact.Hit);

    private TouchTarget TouchOwner(Control hit, TouchGestures gestures, PointF position)
    {
        for (Control? current = hit; current is not null; current = current.Parent)
        {
            if (CanReceive(current) && (GesturesAt(current, position) & gestures) != 0) { return new(current); }
        }
        return default;
    }

    private static TouchGestures GesturesAt(Control control, PointF position) =>
        control.TouchGesturesAt(Difference(position, control.WindowOrigin));

    private void StopSingle(Contact contact, TouchGesturePhase phase)
    {
        var owner = contact.Owner;
        var kind = contact.Gesture;
        contact.Owner = default;
        contact.Gesture = TouchGestures.None;
        if (owner.Control is null) { return; }
        EmitTouch(owner, new(kind, phase, contact.Id, 0, contact.Down.Position, contact.Position, PointF.Empty, 1), contact.Down.Origin);
    }

    private void EmitSingle(Contact contact, TouchGesturePhase phase, PointF delta) =>
        EmitTouch(contact.Owner, new(contact.Gesture, phase, contact.Id, 0, contact.Down.Position, contact.Position, delta, 1),
            contact.Down.Origin);

    private void EmitPinch(Pinch group, TouchGesturePhase phase)
    {
        var midpoint = Midpoint(group.First.Position, group.Second.Position);
        var delta = Difference(midpoint, group.Last);
        group.Last = midpoint;
        var scale = DistanceBetween(group.First.Position, group.Second.Position) / group.Distance;
        EmitTouch(group.Owner, new(TouchGestures.Pinch, phase, group.First.Id, group.Second.Id, group.Start, midpoint, delta, scale),
            group.Second.Down.Origin);
    }

    private void EmitTouch(TouchTarget target, TouchGesture gesture, InputOrigin origin)
    {
        if (target.Control is not { } control) { return; }
        bool cancelled = gesture.Phase == TouchGesturePhase.Cancelled;
        bool justDetached = cancelled && control.Surface is null && control.Attachment == target.Attachment + 1;
        if (control.Attachment != target.Attachment && !justDetached) { return; }
        if (gesture.Phase != TouchGesturePhase.Cancelled && !CanReceive(control)) { return; }
        var previous = _touchOrigin;
        var delivering = _deliveringTouch;
        _deliveringTouch = true;
        _touchOrigin = gesture.Phase == TouchGesturePhase.Cancelled ? InputOrigin.None : origin;
        try
        {
            using var execution = EnterExecution(_routeId);
            control.DeliverTouchGesture(in gesture);
        }
        finally
        {
            _touchOrigin = previous;
            _deliveringTouch = delivering;
        }
    }

    private static bool WithinSlop(Contact contact) => DistanceBetween(contact.Position, contact.Down.Position) <= _touchSlop;
    private static PointF Midpoint(PointF a, PointF b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    private static PointF Difference(PointF a, PointF b) => new(a.X - b.X, a.Y - b.Y);

    private static float DistanceBetween(PointF a, PointF b)
    {
        var delta = Difference(a, b);
        return MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
    }
}
