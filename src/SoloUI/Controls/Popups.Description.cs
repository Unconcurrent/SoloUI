namespace SoloUI.Controls;

public partial class ComboBox
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.ComboBox;
        description.PopupRole = ControlRole.List;
        bool open = _popup is { IsOpen: true };
        if (open) { description.State |= ControlDescriptionState.Expanded; }
        if (_items.Count > 0) { description.Actions |= ControlAction.Expand | ControlAction.Collapse; }
    }

    /// <inheritdoc/>
    protected override async ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        if (action == ControlAction.Collapse) { _popup?.Close(); return true; }
        if (action != ControlAction.Expand) { return await base.PerformDescriptionActionCoreAsync(action, value); }
        if (_popup is { IsOpen: true }) { return true; }
        if (!HasDescriptionPopupOrigin) { return false; }
        if (_popup is not { IsOpen: true }) { await ToggleChoices(DescriptionActionInvocation); }
        return _popup is { IsOpen: true };
    }

}

public partial class DatePicker
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.ComboBox;
        description.PopupRole = ControlRole.Calendar;
        if (HasOpenCalendar) { description.State |= ControlDescriptionState.Expanded; }
        if (!ReadOnly) { description.Actions |= ControlAction.Expand | ControlAction.Collapse; }
    }

    /// <inheritdoc/>
    protected override async ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        if (action == ControlAction.Collapse) { DismissCalendar(); return true; }
        if (action != ControlAction.Expand) { return await base.PerformDescriptionActionCoreAsync(action, value); }
        if (HasOpenCalendar) { return true; }
        if (!HasDescriptionPopupOrigin) { return false; }
        if (!HasOpenCalendar) { await OpenCalendar(DescriptionActionInvocation); }
        return HasOpenCalendar;
    }

}

public partial class MenuItem
{
    /// <inheritdoc/>
    protected override async ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        if (action == ControlAction.Collapse && Submenu is { } submenu) { submenu.Close(); return true; }
        if (action == ControlAction.Expand)
        {
            if (Submenu is not { } child) { return false; }
            if (child.IsOpen) { return true; }
            if (!HasDescriptionPopupOrigin) { return false; }
            if (Parent is Menu menu) { menu.Activate(this, keyboard: true, DescriptionActionInvocation); }
            else if (Parent is MenuBar bar) { bar.ActivateTouchTitle(this, DescriptionActionInvocation); }
            return child.IsOpen;
        }
        if (action != ControlAction.Invoke) { return await base.PerformDescriptionActionCoreAsync(action, value); }
        if (Parent is Menu owner) { owner.Activate(this, keyboard: true, DescriptionActionInvocation); }
        else { await InvokeCommandAsync(DescriptionActionInvocation, showing: null); }
        return true;
    }

}
