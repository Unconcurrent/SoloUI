using System.Drawing;
using SoloUI.Controls;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private sealed class NativeChromeTouch(IPlatformWindow window, Edges edges)
    {
        internal readonly IPlatformWindow Window = window;
        internal readonly Edges Edges = edges;
        internal bool Started;
        internal IWindowTouchInteraction? Interaction;
    }

    private NativeChromeTouch? FindTouchChrome(Control hit, PointF position)
    {
        if (_surface.Root is not Window { HasClientChrome: true, State: WindowState.Normal } window ||
            _surface.Host?.Surface is not { SupportsTouchWindowInteraction: true } native ||
            (_contacts?.Values.Any(static contact => contact.Chrome is not null) ?? false)) { return null; }
        var edges = window.ResizeEdgesAt(position);
        if (native.Capabilities.InteractiveResize && edges != Edges.None) { return new(native, edges); }
        if (!native.Capabilities.InteractiveMove) { return null; }
        for (Control? control = hit; control is not null; control = control.Parent)
        {
            if (control is TitleBar title && title.AdmitsTouchMove(position)) { return new(native, Edges.None); }
        }
        return null;
    }

    private void MoveChromeTouch(Contact contact, NativeChromeTouch chrome, in TouchInput input)
    {
        if (_surface.Host?.Surface != chrome.Window || _surface.Owner.State != WindowState.Normal) { return; }
        contact.Position = input.Position;
        if (!chrome.Started && !WithinSlop(contact))
        {
            chrome.Started = true;
            chrome.Interaction = chrome.Window.BeginTouchWindowInteraction(in contact.Down, chrome.Edges);
        }
        chrome.Interaction?.Move(in input);
    }
}
