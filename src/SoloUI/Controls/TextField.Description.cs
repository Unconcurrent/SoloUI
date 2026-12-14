namespace SoloUI.Controls;

public abstract partial class TextField
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Edit;
        description.Name = !string.IsNullOrEmpty(ToolTipText) ? ToolTipText : Placeholder;
        if (description.StreamText && !_edit.Password) { description.TextDocument = Document; }
        else { description.Value = _edit.Password ? null : Text; }
        if (ReadOnly) { description.State |= ControlDescriptionState.ReadOnly; }
        else { description.Actions |= ControlAction.SetValue; }
        if (_edit.Password) { description.State |= ControlDescriptionState.Password; }
    }

    /// <inheritdoc/>
    protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value)
    {
        if (action != ControlAction.SetValue) { return base.PerformDescriptionActionCoreAsync(action, value); }
        ArgumentNullException.ThrowIfNull(value);
        if (ReadOnly) { return new(false); }
        if (Text == value) { return new(true); }
        if (!Focus()) { return new(false); }
        return new(_edit.ReplaceRange(0, Document.Length, value.AsSpan(), grouped: false));
    }
}

public partial class Label
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Text;
        if (description.StreamText && _document.Length > 0) { description.NameDocument = _document; }
        else if (_document.Length > 0) { description.Name = Text; }
    }
}
