using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Terminal;

internal sealed class TerminalMoveButton : Button, IDragCandidate
{
    private readonly TerminalWindow _owner;
    private Control? _dock;
    private Control? _dragged;
    private DragBadge? _badge;
    private long _touch;
    private string? _returnHint;
    private string _label = "Terminal";

    internal bool HasLocation { get; private set; }

    internal TerminalMoveButton(TerminalWindow owner)
    {
        _owner = owner;
        Style = ButtonStyle.Secondary;
        TrimCaptionAtEnd();
        Padding = new(6, 0);
        PointerFocusable = false;
        Cursor = Cursor.Grab;
        Visible = false;
    }

    internal void SetTarget(Control? source, string label, string? location = null, bool choose = false, bool grip = false)
    {
        _dock = source;
        _label = label;
        HasLocation = location is not null;
        Visible = source is not null || choose;
        if (!Visible) return;
        string text = grip ? $"\u283f Move pane \u00b7 {label}" : choose ? "Return tab\u2026" : $"Return {label}";
        if (Text != text) Text = text;
        _returnHint = choose ? "Choose a docked tab to return to the tab bar."
            : "Drag to the tab bar or another pane edge. Click to move to a new tab.";
        if (_dragged is null) RefreshAffordance();
    }

    private void RefreshAffordance()
    {
        Cursor = _dock is null ? Cursor.Arrow : Cursor.Grab;
        ToolTipText = _returnHint;
    }

    protected override async ValueTask OnClick(ActivationEventArgs e)
    {
        if (_dock is { } dock) _owner.QueueMoveToTab(dock);
        else if (Visible) await _owner.ToggleDockReturnMenu(this, e.Invocation);
    }

    Control IDragCandidate.Owner => this;
    DragCandidateKind IDragCandidate.Kind => DragCandidateKind.Item;

    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (_dock is not null && e.Button == PointerButton.Left && Surface?.Router.RegisterDragCandidate(this, e.Gesture) == true)
            e.PreserveFocus = true;
        return default;
    }

    bool IDragCandidate.OfferMove(PointerEventArgs e)
    {
        if (_dock is not { } dock || Surface?.Router.ClaimDrag(this, e.Gesture) != true) return false;
        BeginDrag(dock);
        FollowDrag(e.WindowPosition);
        return true;
    }

    void IDragCandidate.CandidateEnded() { }

    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        if (_dragged is not null)
        {
            FollowDrag(e.WindowPosition);
            e.Handled = true;
        }
        return default;
    }

    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        if (_dragged is not { } dock || e.Button != PointerButton.Left) return default;
        ResetDrag();
        e.Handled = true;
        if (!e.OutsideSurface) _owner.DropPaneMove(dock, e.WindowPosition);
        return default;
    }

    protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;

    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture.Kind != TouchGestures.Drag) return;
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            if (_touch == 0 && _dragged is null && _dock is { } dock)
            {
                _touch = gesture.ContactId;
                BeginDrag(dock);
                FollowDrag(gesture.Position);
            }
            return;
        }
        if (_touch != gesture.ContactId || _dragged is not { } moving) return;
        if (gesture.Phase == TouchGesturePhase.Updated) { FollowDrag(gesture.Position); return; }
        _touch = 0;
        ResetDrag();
        if (gesture.Phase == TouchGesturePhase.Completed) _owner.DropPaneMove(moving, gesture.Position);
    }

    internal override void CaptureEnded()
    {
        if (_dragged is not null && _touch == 0) ResetDrag();
    }

    private void BeginDrag(Control dock)
    {
        _dragged = dock;
        ToolTipText = null;
        Cursor = Cursor.Grabbing;
        _badge = new DragBadge(_owner, Font, _label, new SizeF(224, Math.Max(24, LocalBounds.Height)));
    }

    private void FollowDrag(PointF point)
    {
        if (_dragged is not { } dock || _badge is not { } badge) return;
        _owner.PreviewPaneMove(dock, point);
        badge.Follow(point);
        if (badge.Owner is null) _owner.AddClientOverlay(badge);
    }

    private void ResetDrag()
    {
        _dragged = null;
        RefreshAffordance();
        if (_badge is { } badge) badge.Owner?.CompositionIfAny?.Remove(badge);
        _badge = null;
        _owner.ClearDockPreview();
    }

    private sealed class DragBadge(Window window, Font font, string label, SizeF size) : VisualPart
    {
        internal void Follow(PointF point)
        {
            var room = window.LocalBounds.Size;
            float x = Math.Clamp(point.X + 10, 0, Math.Max(0, room.Width - size.Width));
            float y = Math.Clamp(point.Y + 12, 0, Math.Max(0, room.Height - size.Height));
            SetPaintBounds(new(x, y, size.Width, size.Height));
        }

        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            var bounds = PaintBounds.GetValueOrDefault();
            context.Canvas.FillRoundedRectangle(bounds, 4, context.Theme.Primary);
            var caption = new RectangleF(bounds.X + 8, bounds.Y, bounds.Width - 16, bounds.Height);
            context.Canvas.DrawString(label, font, caption, context.Theme.PrimaryForeground,
                verticalAlignment: Alignment.Center, trimming: TextTrimming.CharacterEllipsis);
        }
    }
}
