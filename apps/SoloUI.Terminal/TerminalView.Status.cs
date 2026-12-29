using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal;

internal sealed partial class TerminalView
{
    private PaneStatus? _status;
    private PaneFeedback? _feedback;
    private UITimer? _feedbackTimeout;

    internal void ShowFeedback(string message)
    {
        if (ExitCode is not null || _transportFailed || Window is null) { return; }
        if (_feedback is null)
        {
            _feedback = new PaneFeedback
            {
                Name = "TerminalFeedback",
                TextSelectable = false,
                Focusable = false,
                Wrapping = TextWrapping.Wrap,
                Padding = new(12, 8),
            };
            AddPart(_feedback, above: true);
            var timer = new UITimer(this) { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (_, _) =>
            {
                HideFeedback();
                return default;
            };
            _feedbackTimeout = timer;
        }

        _feedback.Text = message;
        _feedback.Visible = true;
        ArrangeFeedback(LocalBounds.Size);
        _feedbackTimeout!.Stop();
        _feedbackTimeout.Start();
    }

    internal override void OnTerminalInput() => HideFeedback();

    // Keys typed while the shell starts reach it, as they do in every terminal.
    private List<byte>? _earlyInput;

    internal override bool HoldsUserInput => _startupCancellation is not null;

    internal override void HoldUserInput(ReadOnlySpan<byte> bytes) => (_earlyInput ??= []).AddRange(bytes);

    private ValueTask SendEarlyInput(TerminalSession session)
    {
        if (_earlyInput is not { } early) { return default; }
        _earlyInput = null;
        return session.SendAsync(early.ToArray());
    }

    private void HideFeedback()
    {
        if (_feedback is not { Visible: true, IsDisposingOrDisposed: false } feedback) { return; }
        _feedbackTimeout?.Stop();
        feedback.Visible = false;
    }

    private void ArrangeFeedback(SizeF size)
    {
        if (_feedback is not { Visible: true } feedback) { return; }
        const float margin = 12;
        float maximum = Math.Clamp(size.Width - 2 * margin, 0, 430);
        var desired = feedback.Measure(new SizeF(maximum, size.Height));
        float width = Math.Min(maximum, desired.Width);
        float height = Math.Min(Math.Max(0, size.Height - margin), desired.Height);
        feedback.ArrangeExact(new((size.Width - width) / 2, Math.Max(0, size.Height - height - margin), width, height));
    }

    private sealed class PaneFeedback : Label
    {
        internal override bool IsHitTarget => false;
        protected override Color DefaultBackColor(Theme theme) => theme.Card;
        protected override Color DefaultForeColor(Theme theme) => theme.Foreground;
    }

    internal void ShowSessionAction(string message, string label, Func<ValueTask> action)
    {
        ShowStatus(message, canDismiss: false);
        _status!.SetAction(label, action);
    }

    private void ClearSessionAction()
    {
        _status?.SetAction(null, null);
        ShowStatus("", canDismiss: false);
    }

    internal void SetStatus(string text)
    {
        if (ExitCode is null && !_transportFailed) { ShowStatus(text, canDismiss: false); }
    }

    private void ShowStatus(string text, bool canDismiss)
    {
        if (text.Length != 0)
        {
            if (_status is null)
            {
                _status = new PaneStatus(this);
                AddPart(_status, above: true);
            }
            _status.ShowMessage(text, canDismiss);
        }
        else if (_status is { } status)
        {
            status.Visible = false;
        }
        UpdatePaint();
    }

    private RectangleF ArrangeStatus(SizeF size)
    {
        if (_status is not { Visible: true } status) { return new RectangleF(PointF.Empty, size); }
        float top = Math.Min(size.Height, GridHeightWithStatus(size) + MoveGripHeight);
        status.Arrange(new RectangleF(0, top, size.Width, size.Height - top));
        return new RectangleF(0, 0, size.Width, status.Bounds.Top);
    }

    internal float GridHeightWithStatus(SizeF size) => Math.Max(0, size.Height - MoveGripHeight -
        (_status is { Visible: true } status ? status.Measure(new SizeF(size.Width, float.PositiveInfinity)).Height : 0));

    private sealed class PaneStatus : StackPanel
    {
        private readonly Label _message = new() { Wrapping = TextWrapping.Wrap, TextSelectable = false, Focusable = false };
        private readonly Button _dismiss = new() { Text = "Dismiss", HorizontalAlignment = Alignment.Start };
        private readonly Button _action = new() { HorizontalAlignment = Alignment.Start, Visible = false };
        private Func<ValueTask>? _invoke;

        internal PaneStatus(TerminalView pane)
        {
            Controls.Add(_message);
            Controls.Add(_dismiss);
            Controls.Add(_action);
            _action.Click += (_, _) => _invoke?.Invoke() ?? default;
            _dismiss.Click += (_, _) =>
            {
                if ((pane.ExitCode is not null || pane._transportFailed) && pane.Window is TerminalWindow owner)
                {
                    owner.RetirePane(pane);
                }
                return default;
            };
        }

        protected override Color DefaultBackColor(Theme theme) => theme.Background;

        protected override Color DefaultForeColor(Theme theme) => theme.Foreground;

        protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.SpacingUnit);

        internal void SetAction(string? label, Func<ValueTask>? action)
        {
            _invoke = action;
            _action.Visible = label is not null;
            if (label is not null) { _action.Text = label; }
        }

        internal void ShowMessage(string text, bool canDismiss)
        {
            _message.Text = text;
            _dismiss.Visible = canDismiss;
            Visible = true;
        }
    }
}
