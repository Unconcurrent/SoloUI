namespace SoloUI.Input;

/// <summary>A composed item drag that competes in the surface's pointer gesture arbitration.</summary>
public abstract class DragBehavior : InputBehavior
{
    private readonly Candidate _candidate;

    /// <summary>Creates a drag behavior to adopt into a control's composition.</summary>
    protected DragBehavior() : base(InputBehaviorPhase.Gesture) => _candidate = new Candidate(this);

    /// <summary>Registers this candidate from its owner's live pointer-down delivery.</summary>
    /// <param name="press">The actual routed press.</param>
    /// <returns>Whether the router admitted this candidate for that press.</returns>
    protected bool RegisterDrag(PointerEventArgs press)
    {
        ArgumentNullException.ThrowIfNull(press);
        var owner = Owner;
        owner?.VerifyOwnerThread();
        return owner?.Surface?.Router.RegisterBehaviorDrag(_candidate, press) == true;
    }

    /// <summary>Claims the gesture before changing the item being dragged.</summary>
    /// <param name="move">The current move supplied by <see cref="OnDragThreshold"/>.</param>
    /// <returns>Whether the active gesture now belongs to this behavior.</returns>
    protected bool TryClaimDrag(PointerEventArgs move)
    {
        ArgumentNullException.ThrowIfNull(move);
        var owner = Owner;
        owner?.VerifyOwnerThread();
        return owner?.Surface?.Router.ClaimBehaviorDrag(_candidate, move) == true;
    }

    /// <summary>Receives a move once the system threshold is crossed, when higher-priority candidates did not claim it.</summary>
    /// <param name="move">Borrowed routed arguments, valid until this call returns.</param>
    protected abstract void OnDragThreshold(PointerEventArgs move);

    /// <summary>Retires this candidate, including on escape, detachment or when another candidate wins.</summary>
    /// <param name="completed">Whether this behavior owned the gesture and the last pointer button was released.</param>
    protected virtual void OnDragEnded(bool completed)
    {
    }

    internal override void Released() => Owner?.Surface?.Router.RemoveBehaviorDrag(_candidate);

    private sealed class Candidate(DragBehavior behavior) : IDragCandidate
    {
        public Control Owner => behavior.Owner ?? throw new InvalidOperationException("The drag behavior is not adopted.");

        public DragCandidateKind Kind => DragCandidateKind.Item;

        public bool OfferMove(PointerEventArgs e)
        {
            behavior.OnDragThreshold(e);
            return false;
        }

        public void CandidateEnded() => behavior.OnDragEnded(completed: false);

        public void CaptureEnded(bool completed) => behavior.OnDragEnded(completed);
    }
}
