namespace SoloUI;

public partial class Window
{
    /// <summary>Renders detached content in memory at the size and scale of a control in this window.</summary>
    /// <remarks>
    /// Uses ordinary layout, damage, painting and completed-paint notifications. No native surface or input recipient is created.
    /// The caller retains ownership of the content and must detach it by disposing the returned presentation before reparenting it.
    /// </remarks>
    /// <param name="content">A visible, detached control to render.</param>
    /// <param name="viewport">The control whose arranged size and scale determine the rendering area.</param>
    /// <returns>The presentation, retired automatically when this window closes.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">The window is not shown, the viewport belongs elsewhere,
    /// or content is attached.</exception>
    /// <exception cref="ObjectDisposedException">The window or content is disposed.</exception>
    public OffscreenContent CreateOffscreenContent(Control content, Control viewport)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(viewport);
        VerifyMutable();
        content.ThrowIfTerminal();
        content.VerifyOwnerThread();
        viewport.VerifyOwnerThread();
        if (Host is not { IsRetiring: false } host || viewport.Window != this || content.Parent is not null ||
            content.Surface is not null || content is SoloUI.Window or SoloUI.Popup)
            throw new InvalidOperationException("Use detached content and a viewport in this shown window.");
        var presentation = new OffscreenContent(host.Application, this, content, viewport);
        content.Invalidate(Affects.Inherited | Affects.Measure | Affects.Paint);
        return presentation;
    }
}
