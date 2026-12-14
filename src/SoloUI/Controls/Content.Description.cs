namespace SoloUI.Controls;

public sealed partial class LinkLabel
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Link;
        if (Text.Length > 0) { description.Name = Text; }
    }
}

public partial class GroupBox
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Group;
        if (Text.Length > 0) { description.Name = Text; }
    }
}

public partial class StatusBar
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Status;
    }
}

public partial class Toolbar
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.ToolBar;
    }
}

public partial class Image
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = Source is null ? ControlRole.Decorative : ControlRole.Image;
    }
}

public partial class Separator
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Separator;
    }
}

public partial class Menu
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Menu;
    }
}

public partial class MenuItem
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.MenuItem;
        description.Name = _display;
        if (Checked) { description.State |= ControlDescriptionState.Checked; }
        if (Submenu is { } submenu)
        {
            description.PopupRole = ControlRole.Menu;
            description.Actions = (description.Actions & ~ControlAction.Invoke) | ControlAction.Expand | ControlAction.Collapse;
            if (submenu.IsOpen) { description.State |= ControlDescriptionState.Expanded; }
        }
    }
}
