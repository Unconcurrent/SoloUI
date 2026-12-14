using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class InspectorScrubLabel : Label
    {
        private readonly NumericBox _input;
        private readonly Func<float, int, float> _step;
        private readonly Action _confirm;
        private Scrub? _scrub;

        internal InspectorScrubLabel(string title, NumericBox input, Func<float, int, float> step, Action confirm)
        {
            Text = title;
            ToolTipText = "Drag left or right to adjust. Escape cancels.";
            TextSelectable = false;
            Focusable = true;
            Cursor = Cursor.ResizeHorizontal;
            _input = input;
            _step = step;
            _confirm = confirm;
        }

        protected override ValueTask OnPointerDown(PointerEventArgs args)
        {
            if (args.Button != PointerButton.Left || args.Modifiers != KeyModifiers.None ||
                !float.TryParse(_input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                !float.IsFinite(value) || !Focus())
            {
                return default;
            }
            _scrub = new(args.WindowPosition, _input.Text, value);
            args.Handled = true;
            return default;
        }

        protected override ValueTask OnPointerMove(PointerEventArgs args)
        {
            if (_scrub is not { } gesture || !args.Buttons.HasFlag(PointerButtons.Left)) { return default; }
            Preview(gesture, args.WindowPosition);
            args.Handled = true;
            return default;
        }

        protected override ValueTask OnPointerUp(PointerEventArgs args)
        {
            if (_scrub is not { } gesture || args.Button != PointerButton.Left) { return default; }
            Preview(gesture, args.WindowPosition);
            _scrub = null;
            args.Handled = true;
            if (_input.Text != gesture.Text) { _confirm(); }
            else { _ = _input.Focus(); }
            return default;
        }

        protected override ValueTask OnKeyDown(KeyEventArgs args)
        {
            if (args.Key == Key.Escape && _scrub is not null)
            {
                Cancel();
                args.Handled = true;
            }
            else if (args.Key is Key.Enter or Key.Space)
            {
                _ = _input.Focus();
                args.Handled = true;
            }
            return default;
        }

        protected override ValueTask OnWheel(WheelEventArgs args)
        {
            if (_scrub is not null) { args.Consume(0, 0); }
            return default;
        }

        internal override void CaptureEnded() => Cancel();

        private void Preview(Scrub gesture, PointF position)
        {
            const float logicalPixelsPerStep = 4;
            int steps = (int)((position.X - gesture.Origin.X) / logicalPixelsPerStep);
            float value = _step(gesture.Value, steps);
            if (float.IsFinite(value))
            {
                _input.Text = value == gesture.Value ? gesture.Text : value.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        private void Cancel()
        {
            var gesture = _scrub;
            _scrub = null;
            if (gesture is { } cancelled && !_input.IsDisposingOrDisposed) { _input.Text = cancelled.Text; }
        }

        private readonly record struct Scrub(PointF Origin, string Text, float Value);
    }
}
