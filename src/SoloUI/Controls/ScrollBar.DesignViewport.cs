using SoloUI.Input;

namespace SoloUI.Controls;

public partial class ScrollBar
{
    private ViewportTracking? _designViewportTracking;

    internal bool TracksDesignViewport => _designViewportTracking is not null;

    internal bool IsOwnedDesignerViewportBar => Parent switch
    {
        ScrollView view => view.GetType() == typeof(ScrollView) && view.OwnsViewportBar(this),
        ItemView items => items.OwnsItemViewportBar(this),
        _ => false,
    };

    internal void BeginDesignViewportTracking(DesignPointerGesture gesture, PointerEventArgs pointer)
    {
        if (Parent is not { } owner || Surface?.Router is not { } router || router.Capture != this ||
            !gesture.Matches(pointer) || !CanTrackDesignViewport(owner)) { return; }

        var tracking = new ViewportTracking(owner, gesture, Orientation, Attachment, owner.Attachment, ReadViewportBasis(owner));
        _designViewportTracking = tracking;
        StartTracking(pointer, router);
        if (ReferenceEquals(_designViewportTracking, tracking) && !_paging && !_dragging) { EndTracking(); }
    }

    internal void MoveDesignViewportTracking(PointerEventArgs pointer)
    {
        if (_designViewportTracking is { } tracking && tracking.Gesture.Matches(pointer) &&
            ContinueDesignViewportTracking(settle: true))
        {
            MoveTracking(pointer);
        }
    }

    internal void RefreshDesignViewportTracking() => _ = ContinueDesignViewportTracking(settle: false);

    internal void StopDesignViewportTracking()
    {
        if (_designViewportTracking is null) { return; }
        EndTracking();
        Surface?.Router.ResolveCursor();
    }

    private bool ContinueDesignViewportTracking(bool settle)
    {
        if (_designViewportTracking is not { } tracking) { return true; }
        if (settle && tracking.Gesture.IsActive && Surface?.Host is { } host)
        {
            host.Frame.SettleCurrentLayout(host.Root);
        }
        if (!ReferenceEquals(_designViewportTracking, tracking)) { return false; }
        if (tracking.Gesture.IsActive && Attachment == tracking.Attachment && Orientation == tracking.Axis &&
            tracking.Owner.Attachment == tracking.OwnerAttachment && CanTrackDesignViewport(tracking.Owner) &&
            tracking.Basis == ReadViewportBasis(tracking.Owner))
        {
            return true;
        }

        StopDesignViewportTracking();
        return false;
    }

    private bool CanTrackDesignViewport(Control owner) =>
        CanTakeInput && ReferenceEquals(Parent, owner) && IsOwnedDesignerViewportBar &&
        WindowFrame.ClipOf(this) is { Width: > 0, Height: > 0 };

    private ViewportBasis ReadViewportBasis(Control owner) => owner switch
    {
        ScrollView view => new(view.Content, view.Content?.Attachment ?? 0,
            IsVertical ? view.VerticalScrollRevision : view.HorizontalScrollRevision, default),
        ItemView items => new(null, 0, 0, items.ReadViewportIdentity()),
        _ => default,
    };

    private readonly record struct ViewportBasis(Control? Content, int ContentAttachment, int ScrollMode, ItemView.ViewportIdentity Items);

    private sealed record ViewportTracking(Control Owner, DesignPointerGesture Gesture,
        Orientation Axis, int Attachment, int OwnerAttachment, ViewportBasis Basis);
}
