namespace SoloUI.Controls;

public sealed partial class PopupButton
{
    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        action == ControlAction.Invoke && _popup is { IsOpen: false } && !HasDescriptionPopupOrigin
            ? new(false) : base.PerformDescriptionActionCoreAsync(action, value);
}

public sealed partial class ColorPicker
{
    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        action == ControlAction.Invoke && _popup is not { IsOpen: true } && !HasDescriptionPopupOrigin
            ? new(false) : base.PerformDescriptionActionCoreAsync(action, value);
}
