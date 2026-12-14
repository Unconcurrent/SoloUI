using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static Result<PlatformException> OpenInspectorChoices(Menu menu, Control opener, bool keyboard, InvocationContext invocation) =>
        menu.OpenAt(opener, opener.LocalBounds, PopupSide.Below, keyboard, invocation, opener: new(opener));
}
