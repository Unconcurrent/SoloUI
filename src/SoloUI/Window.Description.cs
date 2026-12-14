namespace SoloUI;

public partial class Window
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = _showing is null ? ControlRole.Window : ControlRole.Dialog;
        description.Name = Title;
    }
}
