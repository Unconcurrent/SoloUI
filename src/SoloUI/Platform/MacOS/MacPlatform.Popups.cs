namespace SoloUI.Platform.MacOS;

internal sealed partial class MacPlatform
{
    private void DismissOutside(MacSurface? target, bool routedPress = false)
    {
        foreach (var surface in _surfaces)
        {
            // The shared router can distinguish an owner toggle from an ordinary outside click.
            if (surface is MacPopup { GrabsInput: true } popup && !popup.ContainsShowing(target) &&
                (!routedPress || popup.TopLevel != target?.TopLevel))
            {
                popup.Dismiss();
            }
        }
    }
}
