namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandPlatform
{
    internal void PopupParentChanged(WaylandPopupAdapter parent)
    {
        for (int index = _popupStack.Count - 1; index >= 0; index--)
        {
            var popup = _popupStack[index];
            if (popup.TranslatesThrough(parent))
            {
                popup.DismissForParentChange();
            }
        }
    }

    internal void DisposePopupChildren(WaylandSurfaceAdapter parent)
    {
        // Logical children close before an intermediate owner even when their
        // native role is attached farther up the grabbing chain.
        for (int index = _popupStack.Count - 1; index >= 0; index--)
        {
            var popup = _popupStack[index];
            if (popup.IsLogicalDescendantOf(parent))
            {
                popup.Dispose();
            }
        }
    }
}
