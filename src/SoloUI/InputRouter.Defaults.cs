using SoloUI.Input;

namespace SoloUI;

/// <content>
/// The default actions that run after a pointer or key route: focus, the context menu trigger, gesture ends, the window
/// shortcut table, Tab and the Escape popup close. An awaited default, such as a context menu's opening, keeps the route
/// and its input origin until it answered (sections 7 and 19).
/// </content>
internal sealed partial class InputRouter
{
    private bool CaptureHasHeldButtons => _pointer.CaptureHasHeldButtons ?? _pointer.Buttons != PointerButtons.None;

    // Default actions run after the whole route: a press focuses, the last release ends capture and recomputes hover.
    private ValueTask RunPointerDefaults()
    {
        if (_deliveredToDesigner || _surface.Owner.ActiveDesignSurface is { } design && !AcceptsDesignControlInput(design))
        {
            _phase = RoutePhase.PointerFinish;
            return default;
        }

        // The menu default may await its opening event; the rest of the defaults run once it answered.
        var menu = default(ValueTask);
        if (TryStartWindowResize())
        {
            return default;
        }

        if (_pointerKind == PointerRouteKind.Down)
        {
            bool historyPress = TryArmHistoryPointer();
            if (!historyPress) { _surface.EndKeyboardNavigationOutside(HitTest(_pointer.Position)); }
            // Section 7: the press focuses only when nothing on its route already chose focus, such as a handler calling
            // Focus, or a candidate that claimed the gesture inline, such as display text starting a selection, which keeps
            // focus although a plain press passes it by, also when it held focus already.
            if (!historyPress && !_pointerArgs.PreserveFocus && _surface.FocusEpoch == _pointerFocusEpoch &&
                _claimed is null && !PreserveContextSelection())
            {
                FocusNearestFocusable();
            }

            menu = OpenContextMenuForPointer(onRelease: false);
        }
        else if (_pointerKind == PointerRouteKind.Up)
        {
            // A release that opens the menu still ends the gesture afterwards.
            menu = OpenContextMenuForPointer(onRelease: true);
        }

        _phase = RoutePhase.PointerFinish;
        return menu;
    }

    private void FinishPointerDefaults()
    {
        var history = TakeHistoryRelease();
        if (_pointerKind == PointerRouteKind.Up && !CaptureHasHeldButtons && Capture is not null)
        {
            int route = _routeId;
            ReleaseCapture(completed: true);
            if (history.Button != PointerButton.None && IsCurrent(route))
            {
                NavigateHistory(history.Target, history.Button == PointerButton.Forward);
            }
            _hoverRestarts = 0;
            BeginHover(_pointerInside ? HitTest(_lastPointer) : null, hoverOnly: true);
            return;
        }
        else if (_pointerKind == PointerRouteKind.Move)
        {
            OfferMoveToCandidates();
        }

        _phase = RoutePhase.Done;
    }

    private void FocusNearestFocusable()
    {
        if (_route.Count != 0 && _route[0].IsInPointerCommandArea())
        {
            return;
        }

        foreach (var control in _route)
        {
            // A plain click passes through display text that takes focus only when selection starts.
            if (control.Surface == _surface && control.CanHoldFocus && control.PointerFocusable && !control.TakesFocusOnlyBySelection)
            {
                _surface.SetFocus(control);
                return;
            }
        }
    }

    private bool IsInitialUnhandledKeyDown => _key.IsDown && !_keyArgs.Handled && !_key.IsRepeat;

    // Default actions: an unhandled key down that is not a repeat reaches the window's shortcut table; otherwise an
    // unhandled Tab or Shift+Tab moves focus.
    private ValueTask RunKeyDefaults()
    {
        if (TryShowKeyboardWindowMenu())
        {
            _phase = RoutePhase.Done;
            return default;
        }

        if (IsInitialUnhandledKeyDown && _surface.Shortcuts?.TryRaise(_key.Key, _key.Modifiers, _shortcutInvocation) == true)
        {
            _phase = RoutePhase.Done;
            return default;
        }

        if (IsInitialUnhandledKeyDown && _keyArgs.FocusEpoch == _surface.FocusEpoch &&
            _surface.Root is Window window && window.HandleDialogKey(_key.Key, _key.Modifiers, _keyArgs.Invocation))
        {
            _phase = RoutePhase.Done;
            return default;
        }

        // Section 22: Alt alone or F10 enters the window's menu bar, and Alt with an access letter opens that menu.
        if (MenuBarDefault())
        {
            _phase = RoutePhase.Done;
            return default;
        }

        if (TryNavigateHistoryKey())
        {
            _phase = RoutePhase.Done;
            return default;
        }

        if (_key.NativeDefault is { } action)
        {
            action.Allowed = (action.Claimed || !_keyArgs.Handled) && _keyArgs.FocusEpoch == _surface.FocusEpoch;
            _phase = RoutePhase.Done;
            return default;
        }

        if (_key.IsDown && !_keyArgs.Handled && _key.Key == Key.Tab)
        {
            _surface.EndKeyboardNavigation();
            _surface.MoveFocus(forward: (_key.Modifiers & KeyModifiers.Shift) == 0);
        }

        // The Menu key and Shift+F10 open the menu and do nothing else; the route waits for its opening event.
        var menu = OpenContextMenuForKey();
        if (!menu.IsCompletedSuccessfully)
        {
            // The route keeps the key's origin while the opening event runs, so a grabbing menu opens from it.
            _phase = RoutePhase.KeyFinish;
            return menu;
        }

        _phase = RoutePhase.Done;

        _ = menu.AsTask();

        if (IsInitialUnhandledKeyDown && _key.Key == Key.Escape)
        {
            _surface.EndKeyboardNavigation();
        }

        // Section 19: an unhandled Escape closes the innermost popup, the one whose surface has the keyboard.
        if (IsInitialUnhandledKeyDown && _key.Key == Key.Escape && _surface.Root is Popup popup)
        {
            popup.CloseFor(PopupCloseReason.Escape);
        }

        return default;
    }

    // Alt pressed and released with no other key between, F10, or Alt with a title's access letter reach the menu bar of
    // the window this surface shows, when no handler took the key.
    private bool MenuBarDefault()
    {
        var alt = _key.Key is Key.LeftAlt or Key.RightAlt;
        if (_keyArgs.Handled || _surface.Root is not Window { MenuBar: { IsNative: false } bar })
        {
            _altAlone = _altAlone && alt;
            return false;
        }

        if (!_key.IsDown)
        {
            var toggles = alt && _altAlone;
            _altAlone = false;
            if (toggles)
            {
                bar.ToggleKeyboard();
            }

            return toggles;
        }

        if (alt)
        {
            _altAlone = !_key.IsRepeat || _altAlone;
            return false;
        }

        _altAlone = false;
        if (_key.IsRepeat)
        {
            return false;
        }

        if (_key.Key == Key.F10 && _key.Modifiers == KeyModifiers.None)
        {
            bar.ToggleKeyboard();
            return true;
        }

        return _key.Modifiers == KeyModifiers.Alt && _key.Key is >= Key.A and <= Key.Z
            && bar.OpenByAccess((char)('A' + (_key.Key - Key.A)));
    }
}
