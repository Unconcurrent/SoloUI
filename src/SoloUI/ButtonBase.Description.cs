namespace SoloUI;

public abstract partial class ButtonBase
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Button;
        description.Actions |= ControlAction.Invoke;
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        action == ControlAction.Invoke ? InvokeDescriptionActivationAsync() : base.PerformDescriptionActionCoreAsync(action, value);
}
