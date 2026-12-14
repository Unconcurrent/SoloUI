namespace SoloUI;

internal sealed partial class SurfaceRoot
{
    private Control? _keyboardNavigator;

    internal Control? KeyboardRecipient => _keyboardNavigator ?? _focused;

    internal bool CanReceiveKeyboardAfterFocus(Control control) => _keyboardNavigator is null || _keyboardNavigator == control;

    internal bool HoldsKeyboard => Host is { Native: not null, IsRetiring: false } &&
        Owner.Host is { IsActive: true, IsRetiring: false } && !Owner.IsModalBlocked &&
        ReferenceEquals(Owner.Popups.KeyboardSurface ?? Owner.OwnSurface, this);

    internal bool SetKeyboardNavigator(Control navigator)
    {
        if (navigator.Surface != this || !navigator.CanTakeInput || !HoldsKeyboard)
        {
            return false;
        }

        if (_keyboardNavigator != navigator)
        {
            var former = KeyboardRecipient;
            _keyboardNavigator = navigator;
            KeyboardRecipientChanged(former);
        }

        return true;
    }

    internal void EndKeyboardNavigation(Control? navigator = null)
    {
        if (_keyboardNavigator is not { } former || (navigator is not null && navigator != former))
        {
            return;
        }

        _keyboardNavigator = null;
        KeyboardRecipientChanged(former);
    }

    internal CleanupFailures UpdateKeyboardStateCapturing()
    {
        var failures = default(CleanupFailures);
        if (!HoldsKeyboard && KeyboardRecipient is Controls.WebView view)
        {
            failures.Capture(view, static owner => owner.CancelKeyPress());
        }
        UpdateKeyboardAppearance();
        failures.Add(UpdateTextInputRecipientCapturing());
        return failures;
    }

    // A partial paint cannot prove that previously drawn pixels stopped depending on focus.
    // Retain each observed painter until it leaves this surface.
    private HashSet<Control>? _focusPainters;

    internal void ObserveFocusPaint(Control painter) => (_focusPainters ??= []).Add(painter);
    internal void ForgetFocusPaint(Control painter) => _focusPainters?.Remove(painter);

    private void InvalidateFocusPainters()
    {
        if (_focusPainters is null) { return; }
        foreach (var painter in _focusPainters)
        {
            if (painter.Visible) { painter.Invalidate(Affects.Paint); }
        }
    }

    private void UpdateKeyboardAppearance()
    {
        InvalidateFocusPainters();
        _focused?.InvalidateFocusPaint();
        _keyboardNavigator?.InvalidateFocusPaint();
        InvalidateKeyboardFocusAncestors(_focused);
        InvalidateKeyboardFocusAncestors(_keyboardNavigator);
        TextSelection.InvalidateAppearance();
    }

    private void KeyboardRecipientChanged(Control? former)
    {
        FocusEpoch++;
        var failures = CancelKeyPressesLeaving(former, keep: null);
        former?.InvalidateFocusPaint();
        InvalidateKeyboardFocusAncestors(former);
        failures.Add(UpdateKeyboardStateCapturing());
        failures.ThrowIfAny();
    }

    private static void InvalidateKeyboardFocusAncestors(Control? control)
    {
        for (var current = control?.Parent; current is not null; current = current.Parent)
        {
            if (current.PaintsDescendantKeyboardFocus) { current.InvalidateDescendantKeyboardFocus(); }
        }
    }

    internal void EndKeyboardNavigationOutside(Control? hit)
    {
        if (_keyboardNavigator is { } navigator && (hit is null || !IsInsideOf(hit, navigator)))
        {
            EndKeyboardNavigation(navigator);
        }
    }
}
