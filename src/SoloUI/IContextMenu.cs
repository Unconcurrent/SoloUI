using System.Drawing;
using SoloUI.Input;

namespace SoloUI;

/// <summary>
/// The one internal entry the framework uses to open a control's context menu (section 19): right press or release by
/// platform convention, the Menu key and Shift+F10.
/// </summary>
internal interface IContextMenu
{
    /// <summary>Opens the menu for <paramref name="source"/>, the control whose menu it is, while the triggering input is routed.</summary>
    /// <param name="source">The control the menu belongs to.</param>
    /// <param name="anchor">The pointer position in <paramref name="source"/>'s coordinates, or null for a key, to open at it.</param>
    /// <param name="invocation">The trigger's captured input, including across asynchronous opening.</param>
    /// <returns>
    /// Whether the menu opened, once its cancellable opening event completed. The router awaits it as the trigger's default
    /// action within the original route, so input to the surface waits meanwhile (section 6).
    /// </returns>
    ValueTask<bool> OpenFor(Control source, PointF? anchor, InvocationContext invocation);
}
