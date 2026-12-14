using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private sealed class TerminalHistoryBar : ScrollBar
    {
        internal const float OverlayWidth = 12;
        private static readonly TimeSpan _hold = TimeSpan.FromMilliseconds(650);
        private static readonly TimeSpan _fade = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan _frame = TimeSpan.FromMilliseconds(16);
        private UITimer? _fadeTimer;
        private long _lastReveal;
        private byte _opacity;
        private byte _fadeStartOpacity;
        private bool _overlay;

        internal TerminalHistoryBar()
        {
            HorizontalAlignment = Alignment.Stretch;
            VerticalAlignment = Alignment.Stretch;
            PointerLeave += (_, _) =>
            {
                RestartIdleHold();
                return default;
            };
        }

        internal bool Overlay
        {
            get => _overlay;
            set
            {
                if (!Set(ref _overlay, value, Affects.Paint)) { return; }
                ResetOverlay();
                if (value && Surface?.Router.Capture == this) { Reveal(); }
            }
        }

        private bool HasHistory => Maximum - ViewportSize > Minimum;
        private bool DrawsOverlay => _fadeTimer is { IsRunning: true } && _opacity != 0 && HasHistory;
        internal override bool IsHitTarget => !Overlay || DrawsOverlay;
        protected override TouchGestures SupportedTouchGestures => IsHitTarget ? base.SupportedTouchGestures : TouchGestures.None;

        internal void Reveal()
        {
            if (!Overlay || !HasHistory || Application.Current is not { } application || Window is null) { return; }
            _lastReveal = application.Timestamp;
            _fadeStartOpacity = byte.MaxValue;
            var timer = _fadeTimer ??= CreateFadeTimer();
            if (!timer.IsRunning)
            {
                _opacity = 0;
                timer.Interval = _hold;
                timer.Start();
            }
            SetOpacity(byte.MaxValue);
        }

        internal override bool SettleCaptureButton(PointerButton button)
        {
            bool hadGrip = base.SettleCaptureButton(button);
            if (button == PointerButton.Left) { RestartIdleHold(); }
            return hadGrip;
        }

        internal override void CaptureEnded()
        {
            base.CaptureEnded();
            RestartIdleHold();
        }

        private void RestartIdleHold()
        {
            if (!Overlay || !DrawsOverlay || Application.Current is not { } application) { return; }
            _lastReveal = application.Timestamp;
            _fadeStartOpacity = _opacity;
        }

        private UITimer CreateFadeTimer()
        {
            var timer = new UITimer(this);
            timer.Tick += (_, _) =>
            {
                if (Application.Current is { } application) { UpdateFade(timer, application); }
                return default;
            };
            return timer;
        }

        private void UpdateFade(UITimer timer, Application application)
        {
            if (!HasHistory || !IsVisibleInTree)
            {
                timer.Stop();
                SetOpacity(0);
                return;
            }
            long now = application.Timestamp;
            if (IsPointerOver || Surface?.Router.Capture == this)
            {
                _lastReveal = now;
                _fadeStartOpacity = byte.MaxValue;
                SetOpacity(byte.MaxValue);
            }
            var elapsed = application.Time.GetElapsedTime(_lastReveal, now);
            if (elapsed < _hold)
            {
                timer.Interval = _hold - elapsed;
                return;
            }
            var fade = elapsed - _hold;
            if (fade >= _fade)
            {
                timer.Stop();
                SetOpacity(0);
                return;
            }
            SetOpacity((byte)Math.Round(_fadeStartOpacity * (1 - fade / _fade)));
            timer.Interval = _frame;
        }

        private void SetOpacity(byte opacity)
        {
            bool hitChanged = (_opacity == 0) != (opacity == 0);
            if (Set(ref _opacity, opacity, Affects.Paint) && hitChanged) { Surface?.Router.ResolveCursor(); }
        }

        internal void ResetOverlay()
        {
            _fadeTimer?.Stop();
            _opacity = 0;
        }

        internal override void PaintDesignTrack(in PaintContext context, in SizeF area, in RectangleF thumb)
        {
            if (!Overlay)
            {
                base.PaintDesignTrack(in context, in area, in thumb);
                return;
            }
            if (!DrawsOverlay || Parent is not TerminalControl terminal) { return; }
            float width = Math.Min(IsPointerOver ? 8 : 6, Math.Max(0, area.Width - 3));
            var knob = new RectangleF(area.Width - width - 2, thumb.Top + 2, width, Math.Max(0, thumb.Height - 4));
            var color = terminal.TerminalBackground.GetBrightness() < 0.5f ? Color.White : Color.Black;
            int alpha = (_opacity * (IsPointerOver ? 178 : 120) + 127) / byte.MaxValue;
            context.Canvas.FillRoundedRectangle(knob, width / 2, Color.FromArgb(alpha, color));
        }
    }
}
