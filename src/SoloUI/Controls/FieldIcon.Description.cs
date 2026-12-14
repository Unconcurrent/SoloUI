namespace SoloUI.Controls;

internal partial class FieldIcon
{
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        bool interactive = HasActivation || _touchPopup is not null;
        description.Role = interactive ? ControlRole.Button : ControlRole.Decorative;
        if (interactive) { description.Actions |= ControlAction.Invoke; }
    }

    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        if (action != ControlAction.Invoke) { return base.PerformDescriptionActionCoreAsync(action, value); }
        if (_popupAction && !HasDescriptionPopupOrigin) { return new(false); }
        if (HasActivation) { return InvokeDescriptionActivationAsync(); }
        return _touchPopup is { } popup && HasDescriptionPopupOrigin ? InvokePopupAsync(popup) : new(false);
    }

    private async ValueTask<bool> InvokePopupAsync(Func<Input.InvocationContext, ValueTask> popup)
    {
        await popup(DescriptionActionInvocation);
        return true;
    }
}
