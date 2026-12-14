namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserPlatform
{
    internal string ControlledSemantics(Control control, ControlRole? role)
    {
        if (role is null) { return ""; }
        var ids = new List<string>();
        // Bounded by existing native surfaces, using the popup's actual opener rather than inferred geometry.
        foreach (var surface in _surfaces.Values)
        {
            if (surface is BrowserPopup { Events: WindowHost { Popup: { IsOpen: true } popup } } &&
                IsOpener(control, popup.Opener.Control) && surface.Descriptions is { RootDomId.Length: > 0 } descriptions)
            { ids.Add(role is { } popupRole ? descriptions.PopupDomId(popupRole) : descriptions.RootDomId); }
        }
        return string.Join(" ", ids);
    }

    private static bool IsOpener(Control control, Control? trigger)
    {
        for (; trigger is not null; trigger = trigger.Parent) { if (trigger == control) { return true; } }
        return false;
    }
}
