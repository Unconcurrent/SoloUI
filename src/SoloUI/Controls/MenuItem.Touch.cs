using SoloUI.Input;

namespace SoloUI.Controls;

public partial class MenuItem
{
    internal override bool UsesDefaultTouchActivation => Parent is not (Menu or MenuBar);

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture is not { Kind: TouchGestures.Tap, Phase: TouchGesturePhase.Completed } || Surface?.Router is not { } router)
        {
            return;
        }
        var invocation = router.CaptureInvocation(this, InvocationKind.Touch);
        if (Parent is Menu menu) { menu.Activate(this, keyboard: false, invocation); }
        else if (Parent is MenuBar bar) { bar.ActivateTouchTitle(this, invocation); }
    }
}
