using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

public sealed partial class WebView
{
    private PointerButtons _bufferedButtons;
    private HashSet<Key>? _bufferedKeys;

    private IWebViewSession? BufferedSession =>
        _session is { OwnsNativeInput: false } session && AcceptsNativeInput(_attachment) ? session : null;

    private IWebViewSession? FocusedBufferedSession =>
        _prepared.AcceptsInput && Surface is { HoldsKeyboard: true } surface && surface.KeyboardRecipient == this
            ? BufferedSession : null;

    private IWebViewSession? BufferedCoordinateSession =>
        _prepared == _presented && _presented.Bounds == new RectangleF(WindowOrigin, Bounds.Size) ? BufferedSession : null;

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e) => RouteKey(e, isDown: true);

    /// <inheritdoc/>
    protected override ValueTask OnKeyUp(KeyEventArgs e) => RouteKey(e, isDown: false);

    private ValueTask RouteKey(KeyEventArgs e, bool isDown)
    {
        if (FocusedBufferedSession is not { } session) { return default; }
        var key = e.PhysicalKey == Key.None ? e.Key : e.PhysicalKey;
        if (key == Key.None) { return default; }
        if (AdmitKey(key, isDown, e.IsRepeat) && session.HandleKey(e, isDown)) { e.Handled = true; }
        return default;
    }

    private bool AdmitKey(Key key, bool isDown, bool repeat)
    {
        if (!isDown) { return _bufferedKeys?.Remove(key) == true; }
        if (repeat) { return _bufferedKeys?.Contains(key) == true; }
        return (_bufferedKeys ??= []).Add(key);
    }

    internal override void CancelKeyPress()
    {
        base.CancelKeyPress();
        CancelBufferedKeys(_session);
    }

    private void CancelBufferedKeys(IWebViewSession? session)
    {
        if (_bufferedKeys is not { Count: > 0 } keys) { return; }
        keys.Clear();
        session?.CancelKeyGestures();
    }

    private CleanupFailures RetireBufferedInput(IWebViewSession? session)
    {
        var failures = default(CleanupFailures);
        failures.Capture((this, session), static state => state.Item1.CancelBufferedKeys(state.session));
        failures.Capture((this, session), static state => state.Item1.CancelBufferedPointer(state.session));
        failures.Capture(_textInput, static part => part.RetireContext());
        return failures;
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e) => RoutePointer(e, WebViewPointerKind.Down);

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e) => RoutePointer(e, WebViewPointerKind.Move);

    /// <inheritdoc/>
    protected override ValueTask OnPointerUp(PointerEventArgs e) => RoutePointer(e, WebViewPointerKind.Up);

    private ValueTask RoutePointer(PointerEventArgs e, WebViewPointerKind kind)
    {
        if (BufferedCoordinateSession is not { } session)
        {
            CancelBufferedPointer(_session);
            return default;
        }

        var button = ButtonFlag(e.Button);
        switch (kind)
        {
            case WebViewPointerKind.Down:
                if (button == PointerButtons.None || e.OutsideSurface || !InsideCommittedClip(e.WindowPosition)) { return default; }
                _bufferedButtons |= button;
                break;
            case WebViewPointerKind.Up:
                if ((_bufferedButtons & button) == 0) { return default; }
                _bufferedButtons &= ~button;
                break;
            case WebViewPointerKind.Move when _bufferedButtons == PointerButtons.None:
                if (e.Buttons != PointerButtons.None || e.OutsideSurface || !InsideCommittedClip(e.WindowPosition)) { return default; }
                break;
        }

        if (session.HandlePointer(e, kind)) { e.Handled = true; }
        else if (kind == WebViewPointerKind.Down) { _bufferedButtons &= ~button; }
        return default;
    }

    private ValueTask OnHostedPointerLeft(object? sender, PointerEventArgs e)
    {
        if (_bufferedButtons == PointerButtons.None) { BufferedSession?.PointerLeft(); }
        return default;
    }

    internal override void CaptureEnded() => CancelBufferedPointer(_session);

    private void CancelBufferedPointer(IWebViewSession? session)
    {
        if (_bufferedButtons == PointerButtons.None) { return; }
        _bufferedButtons = PointerButtons.None;
        session?.CancelPointerGesture();
    }

    private static PointerButtons ButtonFlag(PointerButton button) => button switch
    {
        PointerButton.Left => PointerButtons.Left,
        PointerButton.Middle => PointerButtons.Middle,
        PointerButton.Right => PointerButtons.Right,
        PointerButton.Back => PointerButtons.Back,
        PointerButton.Forward => PointerButtons.Forward,
        _ => PointerButtons.None,
    };

    private bool InsideCommittedClip(PointF point) => _presented.Clip.Contains(
        LayoutRounding.ContainingPixel(point.X, _presented.Scale), LayoutRounding.ContainingPixel(point.Y, _presented.Scale));

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (BufferedCoordinateSession is { } session && InsideCommittedClip(e.WindowPosition) && session.HandleWheel(e))
        {
            e.Handled = true;
        }
        return default;
    }

    private sealed class WebTextInput(WebView view) : TextInputPart
    {
        private IWebViewSession? _session;
        private SurfaceRoot? _surface;

        internal override bool AcceptsTextInput => view.FocusedBufferedSession?.TextInput is not null;
        protected override TextInputRequest GetTextInputRequest() =>
            _session?.TextInput ?? new(default, string.Empty, 0, 0, false);

        internal override void StartContext()
        {
            _session = view.FocusedBufferedSession;
            _surface = view.Surface;
        }

        protected override void ApplyTextInput(in TextInputEdit edit) => _session?.ApplyTextInput(edit);

        protected override void OnInputContextEnded()
        {
            var session = _session;
            _session = null;
            _surface = null;
            session?.EndTextInput();
        }

        internal void RetireContext() => _surface?.ReleaseTextInput(this);
    }
}
