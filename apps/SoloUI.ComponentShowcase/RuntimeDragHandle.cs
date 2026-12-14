using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.ComponentShowcase;

// An application control uses the same drag threshold, capture and cancellation as built-in draggable items.
internal sealed class RuntimeDragHandle : Label
{
    internal RuntimeDragHandle()
    {
        Text = "Drag this handle";
        Cursor = Cursor.Grab;
        Composition.Add(new MoveHandle(this), CompositionLayer.Content);
    }

    private sealed class MoveHandle(RuntimeDragHandle handle) : DragBehavior
    {
        private PointF _start;
        private float _pressX;
        private bool _dragging;

        protected override ValueTask OnPointerAsync(PointerRouteKind kind, PointerEventArgs args)
        {
            if (kind == PointerRouteKind.Down && args.Button == PointerButton.Left && RegisterDrag(args))
            {
                _start = handle.Location;
                _pressX = args.WindowPosition.X;
            }
            else if (kind == PointerRouteKind.Move && _dragging)
            {
                Move(args);
                args.Handled = true;
            }

            return default;
        }

        protected override void OnDragThreshold(PointerEventArgs move)
        {
            if (TryClaimDrag(move))
            {
                _dragging = true;
                Move(move);
            }
        }

        protected override void OnDragEnded(bool completed)
        {
            if (_dragging && !completed && handle.Parent is not null && !handle.IsDisposed)
            {
                handle.Location = _start;
            }

            _dragging = false;
        }

        private void Move(PointerEventArgs args)
        {
            var room = MathF.Max(0, (handle.Parent?.LocalBounds.Width ?? 0) - handle.LocalBounds.Width);
            var x = Math.Clamp(_start.X + (args.WindowPosition.X - _pressX), 0, room);
            handle.Location = new PointF(x, _start.Y);
        }
    }
}
