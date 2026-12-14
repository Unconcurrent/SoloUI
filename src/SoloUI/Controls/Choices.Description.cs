namespace SoloUI.Controls;

public partial class Button
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        if (Text.Length > 0) { description.Name = Text; }
    }
}

public abstract partial class ChoiceButton
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.CheckBox;
        if (Text.Length > 0) { description.Name = Text; }
        description.Actions |= ControlAction.Toggle;
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        action == ControlAction.Toggle ? InvokeDescriptionActivationAsync() : base.PerformDescriptionActionCoreAsync(action, value);
}

public partial class CheckBox
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.State |= IsChecked switch
        {
            true => ControlDescriptionState.Checked,
            null => ControlDescriptionState.Mixed,
            _ => ControlDescriptionState.None,
        };
    }
}

public partial class Toggle
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        if (IsOn) { description.State |= ControlDescriptionState.Checked; }
    }
}

public partial class RadioButton
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.RadioButton;
        description.Actions = (description.Actions & ~ControlAction.Toggle) | ControlAction.Select;
        if (IsChecked) { description.State |= ControlDescriptionState.Checked | ControlDescriptionState.Selected; }
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        action == ControlAction.Select ? InvokeDescriptionActivationAsync() : base.PerformDescriptionActionCoreAsync(action, value);
}

public partial class ToggleButton
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Actions |= ControlAction.Toggle;
        if (Checked) { description.State |= ControlDescriptionState.Checked; }
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        action == ControlAction.Toggle ? InvokeDescriptionActivationAsync() : base.PerformDescriptionActionCoreAsync(action, value);
}
