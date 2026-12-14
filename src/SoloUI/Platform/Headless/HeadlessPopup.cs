using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Headless;

/// <summary>A headless popup, placed by the contract's anchor rules without screen constraints.</summary>
internal sealed class HeadlessPopup : HeadlessSurface, IPlatformPopup
{
    public HeadlessPopup(HeadlessPlatform platform, HeadlessSurface owner, PopupPlacement placement, ISurfaceEvents events)
        : base(platform, events)
    {
        Owner = owner;
        Placement = placement;
    }

    /// <summary>Gets the surface the popup belongs to.</summary>
    public HeadlessSurface Owner { get; }

    /// <summary>Gets the placement the framework last asked for.</summary>
    public PopupPlacement Placement { get; private set; }
    public bool ConfirmsToolboxPlacement => true;

    /// <summary>Gets the bounds last reported, relative to the owner.</summary>
    public RectangleF PlacedBounds { get; private set; }

    internal PlatformException? RepositionRefusal { get; set; }
    internal InputOrigin OpeningPress { get; init; }

    internal void ReleaseOpeningPress(PointF position)
    {
        var continuing = Platform.IsCurrentOrigin(OpeningPress, Owner, OriginUse.HeldPointerPress)
            ? OpeningPress : InputOrigin.None;
        Owner.ClearButton(PointerButton.Left);
        QueuePointer(PointerInputKind.Up, position, PointerButton.Left, OriginKind.Other, continuingPress: continuing);
    }

    internal void Show()
    {
        IsVisible = true;
        QueueConfiguration(Placement.Size, Owner.DeviceConfiguration.Scale, WindowState.Normal, systemTitleBar: false);
        QueuePlaced();
    }

    /// <inheritdoc/>
    public Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        ThrowIfDisposed();
        if (RepositionRefusal is { } refusal)
        {
            RepositionRefusal = null;
            return new(refusal);
        }
        Placement = placement;
        if (IsVisible)
        {
            QueueConfiguration(placement.Size, Owner.DeviceConfiguration.Scale,
                WindowState.Normal, systemTitleBar: false, placement.Revision);
            QueuePlaced();
        }
        return default;
    }

    /// <summary>Injects the "system" closing the popup, such as an outside click.</summary>
    public void Dismiss(PlatformException? refusal = null)
    {
        ThrowIfDisposed();
        IsVisible = false;
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Dismissed, this) { Error = refusal });
    }

    /// <summary>Computes where a popup appears relative to its anchor, before any screen adjustment.</summary>
    public static RectangleF Place(in PopupPlacement placement)
    {
        var anchor = placement.Anchor;
        var size = placement.Size;
        var horizontalSide = placement.Side is PopupSide.Left or PopupSide.Right;
        var along = horizontalSide
            ? Align(anchor.Top, anchor.Height, size.Height, placement.Alignment)
            : Align(anchor.Left, anchor.Width, size.Width, placement.Alignment);
        var location = placement.Side switch
        {
            PopupSide.Below => new PointF(along, anchor.Bottom),
            PopupSide.Above => new PointF(along, anchor.Top - size.Height),
            PopupSide.Right => new PointF(anchor.Right, along),
            PopupSide.Left => new PointF(anchor.Left - size.Width, along),
            _ => throw new ArgumentOutOfRangeException(nameof(placement), placement.Side, "Unknown popup side."),
        };
        return new RectangleF(location, size);
    }

    private static float Align(float start, float anchorLength, float popupLength, PopupAlignment alignment) => alignment switch
    {
        PopupAlignment.Start => start,
        PopupAlignment.Center => start + ((anchorLength - popupLength) / 2),
        PopupAlignment.End => start + anchorLength - popupLength,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Unknown popup alignment."),
    };

    private void QueuePlaced()
    {
        PlacedBounds = Place(Placement);
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Placed, this)
        {
            Bounds = PlacedBounds,
            PlacementRevision = Placement.Revision,
        });
    }
}
