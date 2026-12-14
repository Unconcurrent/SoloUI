using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly List<DesignMenuShowing> _designMenus = [];

    private bool HandleDesignMenuTitle(PointerEventArgs pointer, DesignSurface surface)
    {
        if (pointer.Modifiers != KeyModifiers.None || pointer.OutsideSurface || HitsLayoutHandle(pointer.WindowPosition) ||
            surface.HitTest(pointer.WindowPosition) is not MenuItem { Parent: MenuBar bar, Submenu: { } menu } title ||
            bar.GetType() != typeof(MenuBar) || !CanRevealMenuItem(title))
        {
            return false;
        }
        OpenDesignMenu(title, menu, pointer, surface, 0);
        return true;
    }

    private ValueTask OnDesignPopupInput(Popup popup, RoutedInputEventArgs args)
    {
        if (!IsActive || _surface is not { } surface) { return default; }
        if (args is KeyEventArgs { Key: Key.F12, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false })
        {
            return CloseDesignerAsync();
        }
        if (HandleDesignCalendarInput(popup, args, surface)) { return default; }
        if (args is KeyEventArgs { Key: Key.Escape, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false })
        {
            if (CancelToolboxPlacement()) { return default; }
            int level = ReadDesignMenuLevel(popup);
            if (level >= 0) { CloseDesignMenus(level); }
        }
        if (args is PointerEventArgs armed && HandlePopupSubmenuPointer(popup, armed, surface)) { return default; }
        if (args is PointerEventArgs pointer && pointer.Button == PointerButton.Left && pointer.Buttons == PointerButtons.Left &&
            pointer.Modifiers == KeyModifiers.None && !pointer.OutsideSurface && AllowsViewportWheel())
        {
            int level = ReadDesignMenuLevel(popup);
            if (level >= 0) { RevealDesignMenuItem(_designMenus[level], pointer, surface, level); }
        }
        return default;
    }

    private int ReadDesignMenuLevel(Popup popup)
    {
        RetireStaleDesignMenus();
        return _designMenus.FindIndex(showing => ReferenceEquals(showing.Popup, popup));
    }

    private void RevealDesignMenuItem(DesignMenuShowing showing, PointerEventArgs pointer, DesignSurface surface, int level)
    {
        var router = showing.Host.Root.Router;
        if (!router.IsCurrentDesignPress(surface, pointer) ||
            router.HitTest(pointer.WindowPosition) is not MenuItem item || !ReferenceEquals(item.Parent, showing.Menu) ||
            !CanRevealMenuItem(item))
        {
            return;
        }
        if (item.Submenu is { } menu) { OpenDesignMenu(item, menu, pointer, surface, level + 1); }
        else { Select(item); }
    }

    private void OpenDesignMenu(MenuItem item, Menu menu, PointerEventArgs pointer, DesignSurface surface, int level)
    {
        if (menu.GetType() != typeof(Menu) || item.Surface?.Router is not { } router ||
            !router.IsCurrentDesignPress(surface, pointer) || !ReferenceEquals(router.Capture, item))
        {
            return;
        }
        OpenDesignMenu(item, menu, router.CaptureInvocation(item, InvocationKind.PointerGesture), level);
    }

    private void OpenDesignMenu(MenuItem item, Menu menu, InvocationContext invocation, int level)
    {
        var basis = new DesignMenuOpener(item, menu, item.Attachment, item.ParentRevision, item.SubmenuRevision);
        if (menu.GetType() != typeof(Menu)) { return; }
        RetireStaleDesignMenus();
        if (new PopupOpener(item).TryToggle(invocation))
        {
            RetireStaleDesignMenus();
            return;
        }
        CloseDesignMenus(level);
        if (_designMenus.Count != level || menu.ShowingPopup is not null || !IsCurrentMenuOpener(basis) ||
            (level == 0 && _original.Popups.KeyboardSurface is not null))
        {
            return;
        }
        DispatchDesignMenu(basis, invocation, level);
    }

    private void RevealFromTouch(InputRouter router, in TouchGesture gesture)
    {
        var hit = router.HitTest(gesture.Position);
        if (hit is null || router.HitTest(gesture.Start) != hit) { return; }
        if (hit is MenuItem { Parent: MenuBar bar, Submenu: { } menu } title &&
            bar.GetType() == typeof(MenuBar) && CanRevealMenuItem(title))
        {
            OpenDesignMenu(title, menu, router.CaptureInvocation(title, InvocationKind.Touch), 0);
        }
        else if (hit.Parent is DatePicker field && field.GetType() == typeof(DatePicker) && field.IsCalendarButton(hit) &&
            IsLiveAuthoringOwner(field))
        {
            OpenDesignCalendar(field, router.CaptureInvocation(hit, InvocationKind.Touch));
        }
    }

    private void OnDesignPopupTouch(Popup popup, InputRouter router, in TouchGesture gesture)
    {
        if (gesture.Phase != TouchGesturePhase.Completed || CrossedTouchPlacementThreshold(gesture) || !AllowsViewportWheel()) { return; }
        int level = ReadDesignMenuLevel(popup);
        if (level < 0 || router.HitTest(gesture.Position) is not MenuItem item || router.HitTest(gesture.Start) != item ||
            !ReferenceEquals(item.Parent, _designMenus[level].Menu) || !CanRevealMenuItem(item)) { return; }
        if (item.Submenu is { } menu) { OpenDesignMenu(item, menu, router.CaptureInvocation(item, InvocationKind.Touch), level + 1); }
        else { Select(item); }
    }

    private void DispatchDesignMenu(DesignMenuOpener basis, InvocationContext invocation, int level)
    {
        void Adopt(Popup popup)
        {
            if (popup.OwnSurface?.Host is not { } host) { return; }
            var showing = new DesignMenuShowing(popup, host, basis);
            if (_designMenus.Count == level && IsCurrentDesignMenu(showing))
            {
                _designMenus.Add(showing);
            }
            else if (OwnsDesignMenu(showing)) { popup.Close(); }
        }
        switch (basis.Item.Parent)
        {
            case MenuBar bar:
                bar.OpenDesignMenu(basis.Item, invocation, Adopt);
                break;
            case Menu menu:
                menu.OpenDesignSubmenu(basis.Item, invocation, Adopt);
                break;
        }
    }

    private bool CanRevealMenuItem(MenuItem item) =>
        item.GetType() == typeof(MenuItem) && item.CanTakeInput && IsLiveMenuChildOwner(item, menuStructure: true);

    private bool IsCurrentMenuOpener(DesignMenuOpener basis) =>
        IsActive && basis.Item.Attachment == basis.Attachment && basis.Item.ParentRevision == basis.ParentRevision &&
        basis.Item.SubmenuRevision == basis.SubmenuRevision && ReferenceEquals(basis.Item.Submenu, basis.Menu) &&
        CanRevealMenuItem(basis.Item) && WindowFrame.ClipOf(basis.Item) is { Width: > 0, Height: > 0 };

    private static bool OwnsDesignMenu(DesignMenuShowing showing) =>
        ReferenceEquals(showing.Popup.OwnSurface?.Host, showing.Host) &&
        ReferenceEquals(showing.Menu.ShowingPopup, showing.Popup);

    private bool IsCurrentDesignMenu(DesignMenuShowing showing) =>
        OwnsDesignMenu(showing) && !showing.Host.IsRetiring && IsCurrentMenuOpener(showing.Opener) &&
        showing.Popup.PresentsBorrowedContent(showing.Menu, showing.Opener.Item);

    private void RetireStaleDesignMenus()
    {
        int index = _designMenus.FindIndex(showing => !IsCurrentDesignMenu(showing));
        if (index >= 0) { CloseDesignMenus(index); }
    }

    private void CloseDesignMenus(int from)
    {
        while (_designMenus.Count > from)
        {
            var showing = _designMenus[^1];
            _designMenus.RemoveAt(_designMenus.Count - 1);
            CancelPopupHeightHistory(showing.Host);
            ClearPopupSubmenuCue(showing.Host);
            if (OwnsDesignMenu(showing)) { showing.Popup.Close(); }
        }
    }

    private readonly record struct DesignMenuOpener(MenuItem Item, Menu Menu, int Attachment, int ParentRevision, int SubmenuRevision);

    private readonly record struct DesignMenuShowing(Popup Popup, WindowHost Host, DesignMenuOpener Opener)
    {
        internal Menu Menu => Opener.Menu;
    }
}
