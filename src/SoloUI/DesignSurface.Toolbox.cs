using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

public sealed partial class DesignSurface
{
    private WindowHost? _toolboxCompanion;
    private ToolboxDrag? _toolboxDrag;
    internal bool HasLiveToolboxDrag => _toolboxDrag is { IsLive: true };
    internal Action? ToolboxPointerLeft { get; set; }
    internal Func<Popup, bool>? OwnsToolboxPopup { get; set; }
    internal Action? ToolboxFocusLeft { get; set; }
    internal Action<SurfaceRoot>? ToolboxPopupPointerLeft { get; set; }

    internal Func<Popup, bool>? ReadToolboxTransfer(IPlatformSurface? recipient) =>
        recipient is not null && _toolboxCompanion is { IsRetiring: false } companion && companion.Native == recipient
            ? OwnsToolboxPopup : null;

    internal void ToolboxDeactivated(IPlatformSurface? recipient)
    {
        if (recipient is null || _window.Host?.Native != recipient)
        {
            ToolboxFocusLeft?.Invoke();
        }
    }

    /// <summary>Pairs this design attachment with its one shown toolbox companion.</summary>
    /// <param name="companion">The separate authoring window.</param>
    public void AttachToolboxCompanion(Window companion)
    {
        ArgumentNullException.ThrowIfNull(companion);
        VerifyLive();
        if (_toolboxCompanion is not null || companion == _window ||
            companion.Host is not { IsRetiring: false, Native: not null } host ||
            host.Application != _window.Host?.Application)
        {
            throw new InvalidOperationException("Attach one separate live toolbox companion to this session.");
        }
        _toolboxCompanion = host;
        host.ToolboxDesign = this;
    }

    internal bool CancelToolboxDrag()
    {
        if (_toolboxDrag is not { IsLive: true } drag) { return false; }
        drag.Retire();
        return true;
    }

    /// <summary>Drags an in-process toolbox item from the companion to this original window.</summary>
    /// <param name="source">The companion control receiving the current live pointer route.</param>
    /// <param name="args">The current companion gesture.</param>
    /// <param name="place">The designer's checked placement on the original window, returning whether it inserted anything.</param>
    /// <returns>The negotiated copy, cancellation, or a typed platform refusal.</returns>
    public ValueTask<Result<DragEffects, PlatformException>> DragToolboxAsync(
        Control source, PointerEventArgs args, Func<PointF, bool> place) =>
        DragToolboxAsync(source, args, place, null);

    internal async ValueTask<Result<DragEffects, PlatformException>> DragToolboxAsync(
        Control source, PointerEventArgs args, Func<PointF, bool> place, Action<ToolboxDrag, PointF?>? observe,
        ToolboxDragVisual? visual = null, WindowHost? popup = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(place);
        VerifyLive();
        if (_window.Host is not { IsRetiring: false } destination || source.Surface?.Host is not { IsRetiring: false } origin ||
            origin != _toolboxCompanion || _window.ActiveDesignSurface != this)
        {
            throw new InvalidOperationException("A toolbox drag needs this original showing and a separate shown companion.");
        }
        if (origin.Native is not { SupportsLocalDesignerDrag: true })
        {
            return new(new PlatformException("This backend does not support in-process toolbox dragging."));
        }

        if (visual is not null && !origin.Native.SupportsRenderedDesignerDrag)
        {
            return new(new PlatformException("This backend does not support rendered Toolbox dragging."));
        }

        if (_toolboxDrag is not null)
        {
            return new(new PlatformException("This session already has an outstanding toolbox drag."));
        }

        if (popup is not null && (popup.Popup is not { } shown || OwnsToolboxPopup?.Invoke(shown) != true))
        {
            return new(new PlatformException("The original Designer popup showing has retired."));
        }
        var receipt = _toolboxDrag = new ToolboxDrag(this, origin, popup ?? destination, place, observe, visual);
        try
        {
            var result = await source.DoDragDropAsync(args, new DragData(receipt), DragEffects.Copy);
            return result.IsSuccess && !receipt.WasPlaced ? new(DragEffects.None) : result;
        }
        finally
        {
            receipt.Retire();
            if (_toolboxDrag == receipt) { _toolboxDrag = null; }
        }
    }
}

internal sealed class ToolboxDrag(DesignSurface session, WindowHost source, WindowHost destination, Func<PointF, bool> place,
    Action<ToolboxDrag, PointF?>? observe = null, ToolboxDragVisual? visual = null)
{
    private InputOrigin _origin;
    private bool _issued;
    private bool _ended;
    private bool _consumed;
    internal bool WasPlaced { get; private set; }
    internal bool IsDelivering { get; private set; }

    internal bool BindPress(WindowHost host, InputOrigin origin)
    {
        if (_ended || host != source || _origin != InputOrigin.None || origin == InputOrigin.None) { return false; }
        _origin = origin;
        return true;
    }

    internal bool TryIssue(IPlatformSurface native, InputOrigin origin)
    {
        if (_issued || !IsLive || source.Native != native || _origin != origin) { return false; }
        _issued = true;
        return true;
    }

    internal bool AimedAt(WindowHost host) => _issued && !_consumed && IsLive && host == destination && !destination.IsRouteSuspended;

    internal bool ObservesPosition => observe is not null;
    internal bool Targets(WindowHost host) => destination == host;
    internal ToolboxDragVisual? Visual => visual;
    private ulong? _projectionAfterPaint;
    internal bool ShowsProjection => IsLive && _projectionAfterPaint is { } version && destination.Frame.PresentedPaintVersion > version;

    internal void SetProjection(bool visible)
    {
        // Keep the moving image until the original showing has actually presented its first projected frame.
        _projectionAfterPaint = visible ? _projectionAfterPaint ?? destination.Frame.PresentedPaintVersion : null;
    }

    internal void Observe(WindowHost target, in DragInput input)
    {
        if (target != destination) { return; }
        if (input.Kind == DragInputKind.Leave) { observe?.Invoke(this, null); }
        else if (AimedAt(target)) { observe?.Invoke(this, input.Position); }
    }

    internal void Deliver(WindowHost target, PointF point, SynchronousDrop? arrival)
    {
        if (arrival is null) { return; }
        if (!AimedAt(target)) { arrival.Refuse(); return; }
        _consumed = true;
        IsDelivering = true;
        try
        {
            observe?.Invoke(this, null);
            if (arrival.Refused) { return; }
            if (place(point))
            {
                WasPlaced = true;
                arrival.Start();
            }
        }
        finally
        {
            IsDelivering = false;
            observe?.Invoke(this, null);
            if (!arrival.Started) { arrival.Refuse(); }
        }
    }

    internal void Retire()
    {
        if (_ended) { return; }
        _ended = true;
        observe?.Invoke(this, null);
    }

    internal bool IsLive => !_ended && source.Root.Host == source && destination.Root.Host == destination &&
        !source.IsRetiring && !destination.IsRetiring && session.Window.ActiveDesignSurface == session;
}
