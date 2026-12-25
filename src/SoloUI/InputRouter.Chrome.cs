using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    internal Result<PlatformException> RequestWindowMove(Control source, PointerEventArgs args)
    {
        if (!TryWindowPress(source, args, out var window, out var origin))
        {
            return RefusedWindowInput();
        }

        var host = _surface.Host;
        HandOffRoute(origin);
        if (host is null || _surface.Host != host || host.Surface != window)
        {
            return RefusedWindowInput();
        }

        return ObserveWindowGesture(host, source, window.BeginInteractiveMove(origin));
    }

    internal Result<PlatformException> RequestWindowMenu(Control source, PointerEventArgs args)
    {
        var origin = args.Invocation.OriginFor(_surface);
        if (!ReferenceEquals(args, _pointerArgs) || source.Surface != _surface ||
            _surface.Host?.Surface is not { } window || origin == InputOrigin.None)
        {
            return RefusedWindowInput();
        }

        if (_surface.Host?.Hosted is { } hosted)
        {
            var anchor = new RectangleF(args.GetPosition(source), SizeF.Empty);
            return hosted.Menu().OpenAt(source, anchor, PopupSide.Below, keyboard: false, args.Invocation);
        }
        var position = args.WindowPosition;
        HandOffRoute();
        return _surface.Host?.Surface == window ? window.ShowSystemMenu(_surface.Host.ToSystem(position), origin) : RefusedWindowInput();
    }

    private bool TryWindowPress(Control source, PointerEventArgs args,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IPlatformWindow? window, out InputOrigin origin)
    {
        window = _surface.Host?.Surface;
        origin = _pressOrigin;
        return window is not null && origin != InputOrigin.None && source.Surface == _surface && source.CanTakeInput &&
            ReferenceEquals(args, _pointerArgs) && IsCurrent(_routeId) && args.Gesture == _gesture &&
            Capture is { } holder && (IsInside(holder, source) || IsInside(source, holder)) &&
            _pointer.Buttons != PointerButtons.None && (_phase is RoutePhase.PointerRoute or RoutePhase.PointerDefaults ||
                _phase == RoutePhase.PointerFinish && _offeredCandidate?.Owner == source);
    }

    private bool TryStartWindowResize()
    {
        var edges = (_surface.Root as Window)?.ResizeEdgesAt(_pointer.Position) ?? Edges.None;
        if (_surface.Root is not Window window || _pointerKind != PointerRouteKind.Down ||
            _pointerArgs.Button != PointerButton.Left || _pointerArgs.Handled ||
            edges == Edges.None ||
            !TryWindowPress(window, _pointerArgs, out var native, out var origin))
        {
            return false;
        }

        var host = _surface.Host;
        HandOffRoute(origin);
        var resized = host is not null && _surface.Host == host && host.Surface == native
            ? ObserveWindowGesture(host, window, native.BeginInteractiveResize(edges, origin)) : RefusedWindowInput();
        if (!resized.IsSuccess && host?.Application is { } application)
        {
            application.Boundary.Observe(application.ReportBuiltInFailureAsync(window, resized.Error));
        }

        return true;
    }

    private bool TryShowKeyboardWindowMenu()
    {
        var origin = RoutedOrigin;
        if (_surface.Root is not Window window || !_key.IsDown || _keyArgs.Handled || _key.IsRepeat ||
            _key.Key != Key.Space || _key.Modifiers != KeyModifiers.Alt || _surface.Host?.Surface is not { } native ||
            origin == InputOrigin.None || !native.Capabilities.SystemMenu)
        {
            return false;
        }

        if (_surface.Host?.Hosted is { } hosted)
        {
            _keyArgs.Handled = true;
            var anchor = new RectangleF(0, 0, 0, window.ChromeTop);
            var result = hosted.Menu().OpenAt(window, anchor, PopupSide.Below, keyboard: true, _keyArgs.Invocation);
            if (!result.IsSuccess)
            {
                var app = _surface.Host.Application;
                app.Boundary.Observe(app.ReportBuiltInFailureAsync(window, result.Error));
            }
            return true;
        }
        var corner = new PointF(0, window.ChromeTop);
        var opened = native.ShowSystemMenu(_surface.Host?.ToSystem(corner) ?? corner, origin);
        if (!opened.IsSuccess && _surface.Host is { } host)
        {
            host.Application.Boundary.Observe(host.Application.ReportBuiltInFailureAsync(window, opened.Error));
        }

        _keyArgs.Handled = true;
        return true;
    }

    private static Result<PlatformException> ObserveWindowGesture(WindowHost host, Control source,
        Result<ValueTask<Result<PlatformException>>, PlatformException> request)
    {
        if (!request.IsSuccess)
        {
            return new(request.Error);
        }

        host.Application.Boundary.Observe(ReportWindowGestureFailureAsync(host, source, request.Value));
        return default;
    }

    private static async ValueTask ReportWindowGestureFailureAsync(WindowHost host, Control source,
        ValueTask<Result<PlatformException>> completion)
    {
        var result = await completion;
        if (!result.IsSuccess && source.Window?.Host == host)
        {
            await host.Application.ReportBuiltInFailureAsync(source, result.Error);
        }
    }

    private static Result<PlatformException> RefusedWindowInput() =>
        new(new PlatformException("The original input is no longer available for this window operation."));
}
