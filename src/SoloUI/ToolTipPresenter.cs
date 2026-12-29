using System.Drawing;

namespace SoloUI;

internal sealed class ToolTipPresenter : IDisposable
{
    private readonly Window _window;
    private readonly UITimer _delay;
    private Request? _request;
    private ToolTipPopup? _popup;
    private ToolTipLabel? _label;

    internal ToolTipPresenter(Window window)
    {
        _window = window;
        _delay = new(window) { Interval = TimeSpan.FromMilliseconds(500) };
        _delay.Tick += Show;
    }

    internal void Pointer(Control hit, Control host, PointF point, string? text = null)
    {
        if (hit.Surface is not { Host: { } nativeHost } surface || host.Surface != surface)
        {
            HideCapturing().ThrowIfAny();
            return;
        }

        Request next = new(host, host.Attachment, surface, nativeHost, point, text);
        if (_request is { } previous && previous.Matches(next)) { return; }
        HideCapturing().ThrowIfAny();
        Start(next);
    }

    internal void ContentChanged(Control host)
    {
        if (_request is not { } request || request.Owner != host) { return; }
        HideCapturing().ThrowIfAny();
        Start(request);
    }

    private void Start(Request request)
    {
        // A detach callback can start a newer request while the earlier popup is being removed.
        if (_request is not null || !IsEligible(request)) { return; }
        _request = request;
        _delay.Start();
    }

    internal CleanupFailures HideCapturing()
    {
        _delay.Stop();
        _request = null;
        ToolTipPopup? popup = _popup;
        _popup = null;
        if (popup is null) { return default; }

        popup.Closed -= Closed;
        CleanupFailures failures = _window.Popups.RemoveCapturing(popup, out _);
        failures.Add(popup.DisposeCapturing());
        return failures;
    }

    internal CleanupFailures HideFor(Control owner) => _request is { } request && request.Owner == owner
        ? HideCapturing() : default;

    internal CleanupFailures Release()
    {
        CleanupFailures failures = HideCapturing();
        ToolTipLabel? label = _label;
        _label = null;
        if (label is not null) { failures.Add(label.DisposeCapturing()); }
        return failures;
    }

    public void Dispose()
    {
        try { Release().ThrowIfAny(); }
        finally { GC.SuppressFinalize(this); }
    }

    private bool IsEligible(Request request) => request.Owner.Window == _window && request.Owner.Surface == request.Surface
        && request.Owner.Attachment == request.Attachment && request.Surface.Host == request.Host
        && request.Host is { Native: not null, IsRetiring: false } && request.Surface.AcceptsInput && request.Owner.IsVisibleInTree
        && (request.Text is null ? request.Owner.HasToolTip : _window.ActiveDesignSurface is not null)
        && !_window.IsModalBlocked && !request.Owner.IsDisposingOrDisposed && !_window.IsDisposingOrDisposed;

    private bool IsCurrent(Request request, ToolTipPopup popup) => _popup == popup
        && _request is { } active && active.Matches(request) && IsEligible(request);

    private ValueTask Show(object sender, EventArgs e)
    {
        _delay.Stop();
        if (_request is not { } request || !IsEligible(request))
        {
            HideCapturing().ThrowIfAny();
            return default;
        }

        CleanupFailures failures = default;
        PlatformException? refusal = null;
        ToolTipPopup? popup = null;
        bool opened = false;
        try
        {
            Control body = request.Text is { } text ? SetLabel(text) : request.Owner.ToolTip ?? SetLabel(
                request.Owner.ToolTipText ?? string.Empty);
            popup = new(request.Owner, body);
            _popup = popup;
            popup.Closed += Closed;
            _window.Popups.Add(popup);
            popup.BorrowContent(body);
            if (IsCurrent(request, popup))
            {
                PointF origin = request.Owner.WindowOrigin;
                float gap = _window.EffectiveTheme.Metrics.SpacingUnit * 2;
                var result = popup.Open(request.Owner, new(request.Pointer.X - origin.X, request.Pointer.Y - origin.Y + gap, 0, 0));
                if (IsCurrent(request, popup))
                {
                    if (result.IsSuccess) { opened = popup.IsOpen; }
                    else { refusal = result.Error; }
                }
            }
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        if (!opened && _popup == popup)
        {
            CleanupFailures cleanup = HideCapturing();
            if (refusal is not null && cleanup.HasFailures) { failures.Add(refusal); }
            failures.Add(cleanup);
        }

        failures.ThrowIfAny();
        return refusal is null ? default : request.Host.Application.ReportBuiltInFailureAsync(request.Owner, refusal);
    }

    private ToolTipLabel SetLabel(string text)
    {
        if (_label is null || _label.IsDisposed) { _label = new(); }
        _label.Text = text;
        return _label;
    }

    private ValueTask Closed(object sender, PopupClosedEventArgs e)
    {
        if (!ReferenceEquals(sender, _popup) || _request is not { } request) { return default; }
        CleanupFailures cleanup = HideCapturing();
        if (e.Reason != PopupCloseReason.Refused)
        {
            cleanup.ThrowIfAny();
            return default;
        }

        PlatformException refusal = new("The system refused to show the tooltip.");
        if (cleanup.HasFailures)
        {
            CleanupFailures failures = default;
            failures.Add(refusal);
            failures.Add(cleanup);
            failures.ThrowIfAny();
        }

        return request.Host.Application.ReportBuiltInFailureAsync(request.Owner, refusal);
    }

    private readonly record struct Request(Control Owner, int Attachment, SurfaceRoot Surface, WindowHost Host, PointF Pointer,
        string? Text)
    {
        internal bool Matches(Request other) => Owner == other.Owner && Attachment == other.Attachment
            && Surface == other.Surface && Host == other.Host && Pointer == other.Pointer && Text == other.Text;
    }
}
