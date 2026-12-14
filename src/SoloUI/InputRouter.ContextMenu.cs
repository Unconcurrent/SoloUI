using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI;

/// <content>The existing context triggers and their nearest eligible control, text or item-menu default.</content>
internal sealed partial class InputRouter
{
    private bool IsContextPointer =>
        !_pointer.OutsideSurface && _pointer.Button == PointerButton.Right && !_pointerArgs.Handled;

    private ValueTask OpenContextMenuForPointer(bool onRelease) =>
        IsContextPointer && ContextMenuOnRelease == onRelease ? OpenRoutedContextMenu(keyboard: false) : default;

    private ValueTask OpenContextMenuForKey()
    {
        var trigger = _key.Key == Key.ContextMenu || (_key.Key == Key.F10 && _key.Modifiers == KeyModifiers.Shift);
        return _key.IsDown && !_key.IsRepeat && !_keyArgs.Handled && trigger && _keyArgs.FocusEpoch == _surface.FocusEpoch
            ? OpenRoutedContextMenu(keyboard: true) : default;
    }

    private ItemView? ItemMenuView()
    {
        foreach (var control in _route)
        {
            if (control is ItemView { ItemContextMenu: not null } view && CanReceive(view)) { return view; }
        }
        return null;
    }

    // The press can change focus before context opening, including when the release is the provider's trigger.
    // Use the same menu precedence here without opening a menu or invoking an item resolver.
    private bool PreserveContextSelection()
    {
        if (!IsContextPointer) { return false; }
        var view = ItemMenuView();
        foreach (var control in _route)
        {
            if (control == view) { break; }
            if (!CanReceive(control)) { continue; }
            if (control.ContextMenuEntry is not null) { return false; }
            if (!control.HasImplicitTextContextMenu) { continue; }
            if (control.GetCapability<IEditTarget>() is not null) { return false; }
            if (_surface.TextSelection.ContextMenuSelectionOwner(control, _pointerArgs.GetPosition(control)) is not null) { return true; }
            if (view is null) { return false; }
        }
        return false;
    }

    private ValueTask OpenRoutedContextMenu(bool keyboard)
    {
        var view = ItemMenuView();
        Control? deferredText = null;
        int deferredAttachment = 0;
        foreach (var control in _route)
        {
            if (!CanReceive(control)) { continue; }
            if (view is { ItemContextMenu: { } resolver } itemView && control == itemView)
            {
                if (TryOpenItemMenu(itemView, resolver, keyboard, out var pending)) { return pending; }
                if (deferredText is not null && deferredText.Attachment == deferredAttachment && CanReceive(deferredText) &&
                    deferredText.RoutedContextMenu is { } deferred)
                {
                    return OpenControlMenu(deferred, deferredText, keyboard);
                }
                view = null;
            }

            if (control.ContextMenuEntry is null && control.HasImplicitTextContextMenu &&
                control.GetCapability<IEditTarget>() is null)
            {
                if (_surface.TextSelection.ContextMenuSelectionOwner(control,
                    keyboard ? null : _pointerArgs.GetPosition(control)) is { } owner &&
                    control.RoutedContextMenu is TextContextMenu text)
                {
                    return OpenControlMenu(text, control, keyboard, owner);
                }
                if (view is not null)
                {
                    if (deferredText is null)
                    {
                        deferredText = control;
                        deferredAttachment = control.Attachment;
                    }
                    continue;
                }
            }

            if (control.RoutedContextMenu is { } menu) { return OpenControlMenu(menu, control, keyboard); }
        }
        return default;
    }

    private bool TryOpenItemMenu(ItemView view, Func<ItemContextMenuTarget, ContextMenu?> resolver, bool keyboard, out ValueTask pending)
    {
        pending = default;
        PointF? point = keyboard ? null : _pointerArgs.GetPosition(view);
        if (view.CaptureItemMenuTarget(_route[0], point, out var anchor) is not { } target) { return false; }
        var inSurface = anchor;
        inSurface.Offset(view.WindowOrigin);
        var invocation = CaptureInvocation(view, keyboard ? InvocationKind.Key : InvocationKind.PointerGesture, inSurface);
        int route = _routeId;
        var menu = resolver(target);
        if (route != _routeId || !CanReceive(view)) { return true; }
        if (menu is null) { return false; }
        pending = Opened(menu.OpenForItem(target, anchor, invocation, keyboard, resolver));
        return true;
    }

    private ValueTask OpenControlMenu(IContextMenu menu, Control presenter, bool keyboard, Control? selectionOwner = null)
    {
        PointF? anchor = keyboard ? null : _pointerArgs.GetPosition(presenter);
        var cause = CaptureInvocation(presenter, keyboard ? InvocationKind.Key : InvocationKind.PointerGesture,
            keyboard ? null : new RectangleF(_pointer.Position, SizeF.Empty));
        return Opened(selectionOwner is not null && menu is TextContextMenu text
            ? text.OpenForSelectedText(selectionOwner, presenter, anchor, cause) : menu.OpenFor(presenter, anchor, cause));
    }

    private static ValueTask Opened(ValueTask<bool> opening)
    {
        if (opening.IsCompletedSuccessfully)
        {
            _ = opening.Result;
            return default;
        }
        return AwaitOpeningAsync(opening);
    }

    private static async ValueTask AwaitOpeningAsync(ValueTask<bool> opening) => _ = await opening;

    internal void ShowTouchContextMenu(IContextMenu menu, Control presenter, PointF local, InvocationContext invocation)
    {
        if (_surface.Host is { } host)
        {
            host.Application.Boundary.Observe(Opened(menu.OpenFor(presenter, local, invocation)));
        }
    }

    private bool ContextMenuOnRelease => _surface.Host?.Application.PlatformIfAny?.ContextMenuOnRelease ?? false;
}
