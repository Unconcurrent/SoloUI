using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Opens an owned popup containing arbitrary controls next to the button.</summary>
public sealed partial class PopupButton : Button
{
    private Popup? _popup;

    /// <summary>Creates a button with no popup.</summary>
    public PopupButton() : base(typeof(PopupButton)) { }

    /// <summary>Gets the button design and its popup content declaration.</summary>
    public static new DesignTable<PopupButton> DesignInfo { get; } =
        DesignTable.Extend<PopupButton>(Button.DesignInfo, static () => new PopupButton())
            .Slot(nameof(Popup), static button => button.Popup, static (button, popup) => button.Popup = popup)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the popup opened by this button. Replacing it detaches the old popup.</summary>
    public Popup? Popup
    {
        get => _popup;
        set
        {
            VerifyMutable();
            if (_popup == value) return;
            value?.VerifyPartOwnerAccess();
            if (value is { OwnerWindow: not null } or { AnchorButton: not null })
                throw new InvalidOperationException("The popup already has an owner.");
            ReleasePopup();
            _popup = value;
            if (value is null) return;
            value.AnchorButton = this;
            value.DismissOutsideAnchor = this;
            Window?.Popups.Add(value);
        }
    }

    /// <inheritdoc/>
    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        if (_popup is { } popup) window.Popups.Add(popup);
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        if (_popup is { } popup) window.Popups.Remove(popup);
        base.OnDetached(window);
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Button != PointerButton.Left || _popup is null) return base.OnPointerDown(e);
        e.Handled = true;
        Press.ActivateFromRoute(e.Invocation);
        return default;
    }

    internal override bool UsesDefaultTouchActivation => _popup is null;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (_popup is not null) RunTouchCommand(in gesture, ActivatePopup);
        else base.OnTouchGesture(in gesture);
    }

    private ValueTask ActivatePopup(InvocationContext cause)
    {
        Press.ActivateFromRoute(cause);
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnClick(ActivationEventArgs e) => TogglePopup(e.Invocation);

    private ValueTask TogglePopup(InvocationContext cause)
    {
        if (_popup is not { } popup || !CanTakeInput || Surface?.Host is not { } showing) return default;
        var result = popup.Toggle(cause, this);
        return result.IsSuccess || cause.Kind == InvocationKind.Accessibility ? default
            : showing.Application.ReportBuiltInFailureAsync(this, result.Error);
    }

    internal void ReleasePopup()
    {
        if (_popup is not { } popup) return;
        _popup = null;
        popup.DismissOutsideAnchor = null;
        popup.AnchorButton = null;
        popup.OwnerWindow?.Popups.Remove(popup);
    }

    private protected override CleanupFailures ReleaseFrameworkState()
    {
        var popup = _popup;
        var failures = base.ReleaseFrameworkState();
        failures.Capture(this, static owner => owner.ReleasePopup());
        if (popup is not null) failures.Capture(popup, static owned => owned.Dispose());
        return failures;
    }
}
