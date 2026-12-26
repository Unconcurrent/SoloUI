using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

// Button routes can retain one completion callback across asynchronous child handlers.
internal sealed partial class InputRouter
{
    private Action? _afterButton;

    private void BeginKey(KeyInput input, TextInputDeliverySequence? textDelivery)
    {
        _key = input;
        NotifyPointerModifiers(input);
        var presenter = _surface.KeyboardRecipient ?? _surface.Root;
        BuildRoute(presenter);
        CaptureHistoryKey(presenter);
        _keyArgs.Reset(input.Key, input.PhysicalKey, input.IsRepeat, input.Modifiers, input.Timestamp,
            _surface.FocusEpoch, textDelivery, isDown: input.IsDown, textKey: input.TextKey,
            nativeClipboard: input.NativeDefault is { Clipboard: true } clipboard ? clipboard : null);
        _phase = RoutePhase.KeyRoute;
        _step = 0;
        _shortcutInvocation = CaptureInvocation(presenter, InvocationKind.Shortcut);
        _afterButton = _surface.Owner.BeforeButtonInput(_keyArgs, input.IsDown);
    }
}
