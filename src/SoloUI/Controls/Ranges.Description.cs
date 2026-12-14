using System.Globalization;

namespace SoloUI.Controls;

public partial class Slider
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Slider;
        description.SetSingleValue(Value);
        description.Range = new(Value, Minimum, Maximum, SmallChange, LargeChange);
        description.Actions |= ControlAction.SetValue | ControlAction.Increment | ControlAction.Decrement;
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        switch (action)
        {
            case ControlAction.SetValue: Value = float.Parse(value ?? "", CultureInfo.InvariantCulture); break;
            case ControlAction.Increment: Value = (float)Math.Clamp((double)Value + SmallChange, Minimum, Maximum); break;
            case ControlAction.Decrement: Value = (float)Math.Clamp((double)Value - SmallChange, Minimum, Maximum); break;
            default: return base.PerformDescriptionActionCoreAsync(action, value);
        }
        return new(true);
    }
}

public partial class NumericBox
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.SpinButton;
        Span<char> text = stackalloc char[32];
        if (!Value.TryFormat(text, out int length, provider: CultureInfo.InvariantCulture) ||
            !text[..length].SequenceEqual(description.Value))
        {
            description.Value = Value.ToString(CultureInfo.InvariantCulture);
        }
        description.Range = new((double)Value, (double)Minimum, (double)Maximum, (double)Step, (double)Step * 10);
        if (!ReadOnly) { description.Actions |= ControlAction.Increment | ControlAction.Decrement; }
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        switch (action)
        {
            case ControlAction.SetValue: Value = decimal.Parse(value ?? "", NumberStyles.Float, CultureInfo.InvariantCulture); break;
            case ControlAction.Increment: MoveBy(1); break;
            case ControlAction.Decrement: MoveBy(-1); break;
            default: return base.PerformDescriptionActionCoreAsync(action, value);
        }
        return new(true);
    }
}

public partial class ProgressBar
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Progress;
        description.State |= ControlDescriptionState.ReadOnly;
        if (IsIndeterminate) { description.State |= ControlDescriptionState.Busy; }
        else
        {
            description.Value = Value.ToString("R", CultureInfo.InvariantCulture);
            description.Range = new(Value, 0, 1, 0, 0);
        }
    }
}

public partial class ScrollBar
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.ScrollBar;
        description.SetSingleValue(Value);
        description.Range = new(Value, Minimum, Math.Max(Minimum, Maximum - ViewportSize), SmallChange, ViewportSize);
        description.Actions |= ControlAction.SetValue | ControlAction.Increment | ControlAction.Decrement;
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        switch (action)
        {
            case ControlAction.SetValue: Value = float.Parse(value ?? "", CultureInfo.InvariantCulture); break;
            case ControlAction.Increment:
                Value = (float)Math.Clamp((double)Value + SmallChange, Minimum, Math.Max(Minimum, Maximum - ViewportSize));
                break;
            case ControlAction.Decrement:
                Value = (float)Math.Clamp((double)Value - SmallChange, Minimum, Math.Max(Minimum, Maximum - ViewportSize));
                break;
            default: return base.PerformDescriptionActionCoreAsync(action, value);
        }
        return new(true);
    }
}
