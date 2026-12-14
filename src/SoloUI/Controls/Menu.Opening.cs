using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class Menu
{
    /// <summary>Opens the menu below <paramref name="anchor"/>, aligned to its start edge.</summary>
    /// <param name="anchor">A shown control of the window the menu opens in.</param>
    /// <returns>Success, or the failure when the system refused the popup.</returns>
    /// <exception cref="InvalidOperationException">The anchor is not in a shown window.</exception>
    /// <exception cref="ObjectDisposedException">The menu is disposed.</exception>
    public Result<PlatformException> Open(Control anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return OpenAt(anchor, anchor.LocalBounds, PopupSide.Below, keyboard: false);
    }

    /// <summary>Opens the menu below its opener, or closes the showing from that same opener.</summary>
    /// <param name="invocation">The routed activation of the opener.</param>
    /// <param name="anchor">The shown control that both triggers and anchors the menu.</param>
    /// <returns>Success when issued or closed, or an explicit refusal.</returns>
    public Result<PlatformException> Toggle(InvocationContext invocation, Control anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        VerifyMutable();
        var opener = new PopupOpener(anchor, this);
        if (!opener.AcceptsActivation(invocation)) { return PopupOpener.RefuseActivation(); }
        return opener.TryToggle(invocation) ? default :
            OpenAt(anchor, anchor.LocalBounds, PopupSide.Below, invocation.Kind == InvocationKind.Key, invocation, opener: opener);
    }

    /// <summary>Opens the menu at <paramref name="point"/>, in <paramref name="parent"/>'s coordinates, as at the pointer.</summary>
    /// <param name="parent">A shown control of the window the menu opens in.</param>
    /// <param name="point">Where the menu's corner goes.</param>
    /// <returns>Success, or the failure when the system refused the popup.</returns>
    /// <exception cref="InvalidOperationException">The parent is not in a shown window.</exception>
    /// <exception cref="ObjectDisposedException">The menu is disposed.</exception>
    public Result<PlatformException> Open(Control parent, PointF point)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return OpenAt(parent, new RectangleF(point, SizeF.Empty), PopupSide.Below, keyboard: false);
    }
}
