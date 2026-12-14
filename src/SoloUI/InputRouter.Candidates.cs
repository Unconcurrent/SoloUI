using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

/// <summary>Which kind of drag a candidate would start, which decides its priority when the threshold is crossed.</summary>
internal enum DragCandidateKind
{
    /// <summary>Moving an item: reordering tabs, columns or tree items, or dragging data out.</summary>
    Item,

    /// <summary>Selecting text inside an item.</summary>
    Selection,
}

/// <summary>
/// A behaviour that could turn the current press into a drag gesture: a tab strip's reordering, a draggable item, a
/// selectable label (section 7). It registers during the press route and is offered the press's moves until one claims.
/// </summary>
internal interface IDragCandidate
{
    /// <summary>Gets the control that receives the gesture when the candidate claims it.</summary>
    Control Owner { get; }

    /// <summary>Gets which kind of drag it would start.</summary>
    DragCandidateKind Kind { get; }

    /// <summary>
    /// Offers a move of the pressed gesture, after the move's route, once the pointer has crossed the system drag threshold
    /// from the press; returns true to claim the gesture. The router tests the threshold, so candidates never do. A
    /// candidate may instead claim inline with ClaimDrag before changing its own state, and return that result.
    /// </summary>
    /// <param name="e">The move's arguments, valid for this call.</param>
    bool OfferMove(PointerEventArgs e);

    /// <summary>
    /// Tells a candidate that never claimed that the gesture ended for it: released, cancelled, claimed by another, or its
    /// control left or became unable to take input. A capture moving to an ancestor's activation during the press is not
    /// an end; a claimer's gesture ends with its CaptureEnded instead.
    /// </summary>
    void CandidateEnded();

    /// <summary>Completes the candidate that held the drag, once its capture ends.</summary>
    void CaptureEnded(bool completed)
    {
    }
}

/// <content>
/// Drag gesture arbitration (section 7): the candidates a press registered, offered its moves once the pointer crossed the
/// drag threshold, in priority order, item drags before text selection and otherwise innermost first, until one claims
/// the gesture and its capture. Every callback may change the tree or the router, so each step after one checks again.
/// </content>
internal sealed partial class InputRouter
{
    private readonly List<IDragCandidate> _candidates = new(4);
    private IDragCandidate[] _offering = new IDragCandidate[4];
    private IDragCandidate? _offeredCandidate;
    private int _candidateGesture;
    private IDragCandidate? _claimed;
    private PointF _pressPosition;
    private bool _thresholdCrossed;

    /// <summary>
    /// Registers <paramref name="candidate"/> for the press <paramref name="gesture"/> while that press is being routed.
    /// </summary>
    /// <returns>False when the press is no longer live or the candidate cannot take input; registering twice is ignored.</returns>
    public bool RegisterDragCandidate(IDragCandidate candidate, int gesture)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (gesture != _gesture || Capture is null || _pointerKind != PointerRouteKind.Down || _phase != RoutePhase.PointerRoute
            || !IsLiveCandidate(candidate))
        {
            return false;
        }

        if (_candidateGesture != gesture)
        {
            _candidates.Clear();
            _candidateGesture = gesture;
            _pressPosition = _pointer.Position;
            _thresholdCrossed = false;
        }

        if (_candidates.Contains(candidate))
        {
            return true;
        }

        // Item drags come first; within a kind the press route registers innermost first, which the order keeps.
        var index = _candidates.Count;
        if (candidate.Kind == DragCandidateKind.Item)
        {
            index = _candidates.FindIndex(registered => registered.Kind == DragCandidateKind.Selection);
            index = index < 0 ? _candidates.Count : index;
        }

        _candidates.Insert(index, candidate);
        return true;
    }

    internal bool RegisterBehaviorDrag(IDragCandidate candidate, PointerEventArgs press) =>
        ReferenceEquals(press, _pointerArgs) && _route.Contains(candidate.Owner) && RegisterDragCandidate(candidate, press.Gesture);

    internal bool ClaimBehaviorDrag(IDragCandidate candidate, PointerEventArgs move) =>
        ReferenceEquals(move, _pointerArgs) && _offeredCandidate == candidate && ClaimDrag(candidate, move.Gesture);

    internal void RemoveBehaviorDrag(IDragCandidate candidate)
    {
        if (_claimed == candidate)
        {
            ReleaseCapture();
        }
        else if (_candidates.Remove(candidate))
        {
            EndCandidate(candidate).ThrowIfAny();
        }
    }

    /// <summary>
    /// Gives the press <paramref name="gesture"/> to <paramref name="candidate"/>: capture and the cursor move to its
    /// control, then the previous holder's press ends without a click and its capture ends, and the other candidates end.
    /// </summary>
    /// <returns>
    /// True when the candidate holds the gesture after those callbacks; false unless it was registered for that live
    /// gesture, or when a callback ended or replaced the gesture meanwhile.
    /// </returns>
    public bool ClaimDrag(IDragCandidate candidate, int gesture)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (gesture != _gesture || _candidateGesture != gesture || !_candidates.Contains(candidate)
            || Capture is not { } holder || !IsLiveCandidate(candidate))
        {
            return false;
        }

        // The claimer's cursor is resolved before anything commits: a throwing cursor hook aborts the claim and leaves the
        // gesture exactly as it was. Then the claim commits before any callback runs, so a callback that ends or replaces
        // the gesture acts on the claimed state through the ordinary paths and is never undone afterwards.
        var owner = candidate.Owner;
        var cursor = CursorOnOwnerPath(owner, _pressPosition, _lastPointer);

        // The cursor hook may have changed the tree or ended the gesture; only a claim still valid now commits.
        if (gesture != _gesture || _candidateGesture != gesture || !_candidates.Contains(candidate) || Capture != holder
            || !IsLiveCandidate(candidate))
        {
            return false;
        }

        _candidates.Remove(candidate);
        _claimed = candidate;
        Capture = owner;
        _capturedCursor = cursor;
        _capturePosition = _pressPosition;
        var failures = ResolveCursorCapturing();

        // The armed activation was not a click after all: another holder's press and capture end; the claimer's own
        // press ends too, but its capture goes on as the new gesture.
        failures.Add(holder != owner ? EndHolder(holder) : CancelPress(owner));

        failures.Add(EndCandidates());
        var holds = _claimed == candidate && Capture == owner && gesture == _gesture;
        failures.ThrowIfAny();
        return holds;
    }

    // After a move's route: once any position the move carried crossed the threshold from the press, the surviving
    // candidates are offered the move in priority order, each at most once, until one claims.
    private void OfferMoveToCandidates()
    {
        if (_candidateGesture != _gesture || _claimed is not null || _candidates.Count == 0 || !CrossedThreshold())
        {
            return;
        }

        // A snapshot of the order, since a callback may remove candidates; one that left or died is skipped.
        var count = _candidates.Count;
        if (_offering.Length < count)
        {
            _offering = new IDragCandidate[Math.Max(count, _offering.Length * 2)];
        }

        _candidates.CopyTo(_offering);
        var gesture = _gesture;
        try
        {
            for (var index = 0; index < count && gesture == _gesture && _claimed is null; index++)
            {
                var candidate = _offering[index];
                // A candidate may claim inline from its OfferMove, before it changes its own state; then nothing is repeated.
                if (!_candidates.Contains(candidate) || !IsLiveCandidate(candidate))
                {
                    continue;
                }

                _offeredCandidate = candidate;
                var claims = candidate.OfferMove(_pointerArgs);
                _offeredCandidate = null;
                if (claims && _claimed is null && gesture == _gesture)
                {
                    ClaimDrag(candidate, gesture);
                }
            }
        }
        finally
        {
            _offeredCandidate = null;
            Array.Clear(_offering, 0, count);
        }
    }

    // Whether the pressed pointer has moved past the system drag threshold, at this move's end or any position it carried.
    private bool CrossedThreshold()
    {
        if (_thresholdCrossed)
        {
            return true;
        }

        var threshold = MathF.Max(0, _surface.DragThreshold);
        _thresholdCrossed = Beyond(_pointer.Position, threshold);
        for (var index = 0; !_thresholdCrossed && index < _pointCount; index++)
        {
            _thresholdCrossed = Beyond(_points[index], threshold);
        }

        return _thresholdCrossed;
    }

    private bool Beyond(PointF position, float threshold)
    {
        var dx = position.X - _pressPosition.X;
        var dy = position.Y - _pressPosition.Y;
        return (dx * dx) + (dy * dy) > threshold * threshold;
    }

    // Escape cancels a claimed drag: capture ends, and the claimer's capture end restores what it moved.
    private bool CancelClaimedDrag(in KeyInput input)
    {
        if (!input.IsDown || input.Key != Key.Escape || _claimed is not { } claimed || Capture != claimed.Owner)
        {
            return false;
        }

        ReleaseCapture();
        return true;
    }

    // Every end of the gesture ends its arbitration; every candidate is told even when one throws.
    private CleanupFailures ForgetCandidates()
    {
        _claimed = null;
        _thresholdCrossed = false;
        return EndCandidates();
    }

    // Removes every candidate, telling each after it left the list, so a callback sees a consistent router.
    private CleanupFailures EndCandidates()
    {
        var failures = default(CleanupFailures);
        while (_candidates.Count > 0)
        {
            var candidate = _candidates[^1];
            _candidates.RemoveAt(_candidates.Count - 1);
            failures.Add(EndCandidate(candidate));
        }

        return failures;
    }

    // Drops the candidates whose control left the surface or can no longer take input.
    private CleanupFailures RevalidateCandidates(Control? root)
    {
        var failures = default(CleanupFailures);
        for (var index = _candidates.Count - 1; index >= 0; index--)
        {
            if (index >= _candidates.Count)
            {
                continue;
            }

            var candidate = _candidates[index];
            if ((root is not null && IsInside(candidate.Owner, root)) || !IsLiveCandidate(candidate))
            {
                _candidates.RemoveAt(index);
                failures.Add(EndCandidate(candidate));
            }
        }

        return failures;
    }

    // Each owed callback runs even when another threw; the failures are returned for the cleanup guarantee.
    private static CleanupFailures EndCandidate(IDragCandidate candidate)
    {
        var failures = default(CleanupFailures);
        try
        {
            candidate.CandidateEnded();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    // Ends a capture holder's press without activating, then its capture, each even when the other threw.
    private CleanupFailures EndHolder(Control holder)
    {
        var failures = default(CleanupFailures);
        try
        {
            holder.CancelPointerPress();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        try
        {
            holder.EndCapture(_surface);
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    // Ends a press without activating, keeping its failure for the cleanup guarantee.
    private static CleanupFailures CancelPress(Control control)
    {
        var failures = default(CleanupFailures);
        try
        {
            control.CancelPointerPress();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    private bool IsLiveCandidate(IDragCandidate candidate) =>
        candidate.Owner.Surface == _surface && candidate.Owner.CanTakeInput;
}
