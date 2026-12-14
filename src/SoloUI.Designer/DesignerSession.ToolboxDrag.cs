using System.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ToolboxPress? _toolboxPress;

    private bool CanUseSpecimen(ToolboxCard card) =>
        IsActive && card.Example is { } example && card.Presented && card.MountedVisit == card.Visit &&
        card.TryInput?.Checked != true && card.Surface?.Host == _toolboxWindow.Host &&
        example.Root.Parent == card.PreviewSlot && example.Root.Attachment == example.Attachment &&
        IsInToolboxViewport(card.PreviewSlot.Specimen) && IsFilteredToolboxEntry(card.Entry);

    private sealed class ToolboxSpecimen : Control
    {
        internal ToolboxSpecimen(DesignerSession session, ToolboxCard card)
        {
            Name = "Specimen" + card.Entry.DisplayName;
            Cursor = Cursor.Grab;
            Activation = new Press(this) { RepeatsEnter = false };
            Activation.Click += (_, _) =>
            {
                session.BeginToolboxPlacement(card);
                return default;
            };
            Composition.Add(new ToolboxGesture(session, card), CompositionLayer.Content);
            Composition.Add(new PreparedOutline(ResolveFocusOutline), CompositionLayer.Content);
        }

        internal Press Activation { get; }

        private OutlineStroke? ResolveFocusOutline(in PaintContext context) => IsFocused && !LocalBounds.IsEmpty
            ? new(LocalBounds, context.Theme.Ring, context.Theme.Metrics.BorderWidth) : null;
    }

    private bool IsToolboxPressLive(ToolboxPress press) =>
        ReferenceEquals(_toolboxPress, press) && CanUseSpecimen(press.Card) &&
        press.Source.Attachment == press.Attachment && press.Card.Example?.Root == press.Example &&
        press.Card.Visit == press.Visit;

    private bool DropToolboxPress(ToolboxPress press, DesignSurface surface, PointF point)
    {
        if (press.PopupShowing is { } showing)
        {
            return PlacePopupMenuToolbox(press.Card, showing, point, () => IsToolboxPressLive(press), press.PopupSubmenuTarget);
        }
        if (!IsToolboxPressLive(press) || _surface != surface || surface.HitTest(point) is not { } hit) { return false; }
        bool placed = PlaceToolboxPress(press, surface, hit, point);
        if (IsActive) { _toolboxStatus.Text = _status.Text; }
        return placed;
    }

    private bool PlaceToolboxPress(ToolboxPress press, DesignSurface surface, Control hit, PointF point)
    {
        if (ReadRegisteredStack(press.Card, hit) is { } stack)
        {
            return PlaceRegisteredStackButton(press.Card, stack, press.RegisteredStack);
        }
        return IsSemanticToolboxEntry(press.Card.Entry)
            ? PlaceSemanticToolboxDrop(press, surface, hit, point)
            : PlaceProjectedToolboxControl(press.Card, hit, point, press.Visual, useHotspot: true, press.GroupBox);
    }

    private void RetireToolboxPress(ToolboxPress press)
    {
        if (!ReferenceEquals(_toolboxPress, press)) { return; }
        _toolboxPress = null;
        DisposeRegisteredStack(ref press.RegisteredStack);
        press.Source.Activation.CancelPointer();
        UpdateToolboxCursors(_placing is null ? null : Cursor.Crosshair);
    }

    private sealed record ToolboxPress(ToolboxSpecimen Source, Control Example, ToolboxCard Card, int Attachment, int Visit, PointF Hotspot)
    {
        internal bool Started { get; set; }
        internal ToolboxDragVisual? Visual { get; set; }
        internal ToolboxGroupBoxSite? GroupBox { get; set; }
        internal DesignMenuShowing? PopupShowing { get; init; }
        internal PopupMenuToolboxSite? PopupSubmenuTarget { get; set; }
        internal RegisteredStackPreview? RegisteredStack;
    }

    private sealed class ToolboxGesture(DesignerSession session, ToolboxCard card) : DragBehavior
    {
        private ToolboxPress? _press;

        protected override ValueTask OnPointerAsync(PointerRouteKind kind, PointerEventArgs args)
        {
            if (kind == PointerRouteKind.Down && args.Button == PointerButton.Left &&
                Owner is ToolboxSpecimen source && CanDragToolboxEntry(card.Entry) &&
                card.HasRenderedSpecimen && session.CanUseSpecimen(card) &&
                card.Example is { Root: { } example } && RegisterDrag(args))
            {
                _press = session._toolboxPress = new(source, example, card, source.Attachment, card.Visit, args.GetPosition(source))
                {
                    PopupShowing = session.UsesPopupMenuToolbox(card.Entry) ? session.CurrentToolboxMenu() : null,
                };
            }
            return default;
        }

        protected override void OnDragThreshold(PointerEventArgs move)
        {
            if (_press is not { } press || session._surface is not { } surface ||
                Application.Current is not { } application || !session.IsToolboxPressLive(press) || !TryClaimDrag(move))
            {
                return;
            }

            if (!session.IsToolboxPressLive(press)) { return; }
            press.Visual = ToolboxDragVisual.Capture(press.Example, press.Source.WindowOrigin, press.Hotspot);
            if (press.Visual is null)
            {
                session.SetToolboxStatus("The component has not painted yet.");
                return;
            }
            session.StopHeldViewportBar();
            session.StopSplitDivider();
            session.ClearRevealNavigation();
            session._placing = null;
            session._placementCard = null;
            session.ClearArmedToolboxVisual();
            session.SelectToolboxEntry(card.Entry);
            session.UpdateToolboxCursors(Cursor.Grabbing);
            session.SetToolboxStatus(string.Empty);
            press.Started = true;
            var pending = surface.DragToolboxAsync(press.Source, move,
                point => session.DropToolboxPress(press, surface, point),
                (receipt, point) => session.ObserveSemanticToolboxDrag(press, receipt, point), press.Visual, press.PopupShowing?.Host);
            application.Dispatcher.Post(() => ReportAsync(session, press, pending));
        }

        protected override void OnDragEnded(bool completed)
        {
            if (_press is { Started: false } press) { session.RetireToolboxPress(press); }
            _press = null;
        }

        private static async ValueTask ReportAsync(DesignerSession session, ToolboxPress press,
            ValueTask<Result<DragEffects, PlatformException>> pending)
        {
            try
            {
                var result = await pending;
                if (!result.IsSuccess && session.IsToolboxPressLive(press)) { session.SetToolboxStatus(result.Error.Message); }
            }
            finally
            {
                session.RetireToolboxPress(press);
                press.Visual?.Dispose();
            }
        }
    }
}
