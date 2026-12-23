using SoloUI.Input;

namespace SoloUI.Platform.Windows;

// OLE's drag loop follows the mouse and cannot be started from a touch contact, so a drag begun by a held finger is
// carried between this application's own windows. A drop into another program needs the mouse.
internal sealed partial class WindowsPlatform : ILocalDragHost<WindowsSurface>
{
    private LocalDrag<WindowsSurface>? _touchDrag;
    private (WindowsSurface? Source, uint Contact) _touchDragContact;

    internal Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartTouchDrag(
        WindowsSurface source, uint contact, DragData data, DragEffects allowed, InputOrigin origin)
    {
        allowed &= DragEffects.Copy | DragEffects.Move | DragEffects.Link;
        if (_touchDrag is not null || allowed == DragEffects.None)
        {
            return new(new PlatformException("Another drag is running, or this one allows no effect."));
        }
        if (data.Toolbox is { } toolbox && (allowed != DragEffects.Copy || !toolbox.TryIssue(source, origin)))
        {
            return new(new PlatformException("The Toolbox copy needs a current local placement request."));
        }

        // The window answers a hover in a later turn of the loop, and reports the drop through CompleteDrop.
        var drag = new LocalDrag<WindowsSurface>(this, source, data, allowed, settlesDrop: false);
        _touchDrag = drag;
        _touchDragContact = (source, contact);
        return new(drag.Completion);
    }

    // The contact stays with the drag until it lifts, even when the drag ended first, so its remaining messages never
    // reach the window as a new touch.
    internal bool CarriesTouch(WindowsSurface source, uint contact) => _touchDragContact == (source, contact);

    internal void RouteTouchDrag(WindowsSurface source, Win32.Point screen, bool release)
    {
        if (release) { _touchDragContact = default; }
        if (_touchDrag is not { } drag || drag.Source != source) { return; }
        var local = screen;
        var target = _surfaces.TryGetValue(Win32.WindowFromPoint(screen), out var hit) && hit.Visible &&
            Win32.ScreenToClient(hit.Handle, ref local) != 0 ? hit : null;
        drag.Route(target, target?.LogicalPoint(local) ?? default, WindowsKeys.Modifiers(), release);
    }

    /// <summary>
    /// Ends the drag without a drop: the system took the contact away, a second finger came down, Escape was pressed or
    /// the application stopped being the active one. Returns whether a drag was under way.
    /// </summary>
    internal bool CancelTouchDrag()
    {
        _touchDragContact = default;
        if (_touchDrag is not { } drag) { return false; }
        drag.Cancel();
        return true;
    }

    internal void AcceptTouchDrag(WindowsSurface target, DragSessionId session, DragEffects effect) =>
        _touchDrag?.Accept(target, session, effect);

    internal void CompleteTouchDrop(WindowsSurface target, DragSessionId session, bool delivered) =>
        _touchDrag?.CompleteDrop(target, session, delivered);

    internal void RetireTouchDrag(WindowsSurface surface)
    {
        if (_touchDragContact.Source == surface) { _touchDragContact = default; }
        _touchDrag?.Retire(surface);
    }

    DragSessionId ILocalDragHost<WindowsSurface>.NextDragSession() => NextDragSession();

    bool ILocalDragHost<WindowsSurface>.ReceivesDrop(WindowsSurface surface) =>
        surface.Handle != 0 && surface.Visible && Win32.IsWindowEnabled(surface.Handle) != 0;

    void ILocalDragHost<WindowsSurface>.DeliverDrag(WindowsSurface surface, in DragInput input)
    {
        if (surface.Handle != 0) { surface.ReceiveTouchDrag(input); }
    }

    void ILocalDragHost<WindowsSurface>.SettleDrag() { }

    // A finger has no cursor to change, and the designer draws a carried toolbox item itself.
    void ILocalDragHost<WindowsSurface>.ShowDragEffect(WindowsSurface source, DragEffects accepted) { }

    void ILocalDragHost<WindowsSurface>.EndDrag(WindowsSurface source) => _touchDrag = null;
}
