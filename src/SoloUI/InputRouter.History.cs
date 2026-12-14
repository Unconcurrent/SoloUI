using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal interface IHistoryNavigationView
{
    ValueTask<Result<bool, Exception>> NavigateHistoryAsync(bool forward, CancellationToken inputLifetime);
}

internal sealed partial class InputRouter
{
    private HistoryTarget _historyKeyTarget;
    private HistoryTarget _historyPointerTarget;
    private int? _historyPointerDownEpoch;
    private HistoryPress _historyPress;
    private HistoryPress _historyRelease;

    private bool OwnsHistoryInput => _surface.Root is Window && _surface.HoldsKeyboard &&
        _surface.Owner.ActiveDesignSurface is null && !_surface.Owner.Popups.IsChangingGrab;

    private static Control? HistoryViewFor(Control? source)
    {
        for (var control = source; control is not null; control = control.Parent)
        {
            if (control is IHistoryNavigationView) { return control; }
        }
        return null;
    }

    private HistoryTarget HistoryTargetFor(Control source, int inputEpoch) =>
        OwnsHistoryInput && source.CanTakeInput && _routeHost is { } showing &&
        showing.HistoryInputEpoch == inputEpoch && HistoryViewFor(source) is { } view
            ? new(source, source.Attachment, view, view.Attachment, showing, inputEpoch) : default;

    private bool CanNavigateHistory(in HistoryTarget target) =>
        target.Showing is { } showing && showing == _surface.Host && OwnsHistoryInput &&
        target.InputEpoch == showing.HistoryInputEpoch &&
        target.Source is { CanTakeInput: true } source && source.Surface == _surface && source.Attachment == target.SourceAttachment &&
        target.View is { CanTakeInput: true } view && view.Attachment == target.ViewAttachment && HistoryViewFor(source) == view;

    private void CaptureHistoryKey(Control presenter)
    {
        _historyKeyTarget = _key is { IsDown: true, IsRepeat: false, Modifiers: KeyModifiers.None } &&
            _key.Key is Key.BrowserBack or Key.BrowserForward && _routeHost is { } showing
                ? HistoryTargetFor(presenter, showing.HistoryInputEpoch) : default;
    }

    private bool TryNavigateHistoryKey()
    {
        if (!IsInitialUnhandledKeyDown || _keyArgs.FocusEpoch != _surface.FocusEpoch ||
            _surface.KeyboardRecipient != _historyKeyTarget.Source || !CanNavigateHistory(_historyKeyTarget))
        {
            return false;
        }
        _keyArgs.Handled = true;
        NavigateHistory(_historyKeyTarget, forward: _key.Key == Key.BrowserForward);
        return true;
    }

    // Inspect ownership before the ordinary pointer Down is allowed to dismiss a grab.
    private void BeginHistoryPointer(in PointerInput input)
    {
        _historyPointerTarget = default;
        _historyPointerDownEpoch = null;
        _historyRelease = default;
        if (input.Kind == PointerInputKind.Down)
        {
            _historyPress = default;
            if (input is { Button: PointerButton.Back or PointerButton.Forward, Modifiers: KeyModifiers.None, OutsideSurface: false } &&
                Capture is null && OwnsHistoryInput && _routeHost is { } showing)
            {
                _historyPointerDownEpoch = showing.HistoryInputEpoch;
            }
        }
        else if (input.Kind == PointerInputKind.Up && _historyPress.Button == input.Button)
        {
            _historyRelease = _historyPress;
            _historyPress = default;
        }
    }

    private void CaptureHistoryPointer(Control target)
    {
        if (_historyPointerDownEpoch is { } epoch && PointerHitAt(_pointer.Position) == target)
        {
            _historyPointerTarget = HistoryTargetFor(target, epoch);
        }
    }

    private bool TryArmHistoryPointer()
    {
        if (_pointerArgs.Handled || _claimed is not null || Capture != _historyPointerTarget.Source ||
            !CanNavigateHistory(_historyPointerTarget))
        {
            return false;
        }
        _historyPress = new(_historyPointerTarget, _gesture, _pointer.Button);
        return true;
    }

    private HistoryPress TakeHistoryRelease()
    {
        var press = _historyRelease;
        _historyRelease = default;
        if (press.Button == PointerButton.None || _pointerKind != PointerRouteKind.Up || _pointerArgs.Handled || _claimed is not null ||
            _pointer.Modifiers != KeyModifiers.None || _pointer.ContinuingPress != InputOrigin.None ||
            press.Gesture != _gesture || Capture != press.Target.Source || !CanNavigateHistory(press.Target))
        {
            return default;
        }
        var hit = PointerHitAt(_pointer.Position);
        return hit is { CanTakeInput: true } && HistoryViewFor(hit) == press.Target.View ? press : default;
    }

    private void RetireHistoryPress()
    {
        _historyPress = default;
        _historyRelease = default;
    }

    private void NavigateHistory(in HistoryTarget target, bool forward)
    {
        if (target.Showing is { } showing && target.View is IHistoryNavigationView view && CanNavigateHistory(target))
        {
            showing.Application.Boundary.Observe(NavigateHistoryAsync(target, view, forward));
        }
    }

    private static async ValueTask NavigateHistoryAsync(HistoryTarget target, IHistoryNavigationView commands, bool forward)
    {
        var showing = target.Showing;
        var lifetime = showing.HistoryInputLifetime;
        var result = await commands.NavigateHistoryAsync(forward, lifetime);
        var view = target.View;
        if (!result.IsSuccess && !lifetime.IsCancellationRequested &&
            view.Attachment == target.ViewAttachment && view.Surface?.Host == showing)
        {
            await showing.Application.ReportBuiltInFailureAsync(view, result.Error);
        }
    }

    private readonly record struct HistoryTarget(Control Source, int SourceAttachment, Control View, int ViewAttachment,
        WindowHost Showing, int InputEpoch);
    private readonly record struct HistoryPress(HistoryTarget Target, int Gesture, PointerButton Button);
}
