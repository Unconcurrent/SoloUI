using System.Globalization;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private bool TryAction(DbusMessage request, AtSpiNode node, ControlDescription description, ref DbusReader reader)
    {
        ControlAction action = ControlAction.None;
        AtSpiNode? target = node;
        string? value = null;
        bool property = false;
        if (request.Interface == AtSpiWire.Action && request.Member == "DoAction")
        {
            if (!reader.TryInt32(out int index)) { return false; }
            action = AtSpiWire.ActionAt(description.Actions, index).Action;
        }
        else if (request.Interface == AtSpiWire.Component && request.Member == "GrabFocus") { action = ControlAction.Focus; }
        else if (request.Interface == AtSpiWire.Component && request.Member == "ScrollTo")
        {
            if (!reader.TryUInt32(out _)) { return false; }
            action = ControlAction.ScrollIntoView;
        }
        else if (request.Interface == AtSpiWire.EditableText && request.Member == "SetTextContents")
        {
            if (!reader.TryString(out value)) { return false; }
            action = ControlAction.SetValue;
        }
        else if (request.Interface == AtSpiWire.Properties && request.Member == "Set")
        {
            if (!ReadRangeValue(ref reader, description.Range, out value)) { return false; }
            property = true;
            action = ControlAction.SetValue;
        }
        else if (request.Interface == AtSpiWire.Selection && request.Member is "SelectChild" or "DeselectChild" or "DeselectSelectedChild")
        {
            if (!reader.TryInt32(out int index)) { return false; }
            target = request.Member == "DeselectSelectedChild" ? node.SelectedChild(index) : node.Child(index);
            action = request.Member != "SelectChild" ? ControlAction.RemoveSelection
                : description.State.HasFlag(ControlDescriptionState.MultipleSelection) ? ControlAction.AddSelection : ControlAction.Select;
        }
        else { return false; }
        DispatchAction(request, target, action, value, property);
        return true;
    }

    private static bool ReadRangeValue(ref DbusReader reader, ControlValueRange? range, out string? value)
    {
        value = null;
        if (!reader.TryString(out string contract) || contract != AtSpiWire.Value ||
            !reader.TryString(out string name) || name != "CurrentValue" || !reader.TryContainer(out var number) ||
            !number.TryDouble(out double numeric) || !double.IsFinite(numeric) ||
            range is not { } limits || numeric < limits.Minimum || numeric > limits.Maximum) { return false; }
        value = numeric.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    private void DispatchAction(DbusMessage request, AtSpiNode? node, ControlAction action, string? value, bool property)
    {
        var reply = request.CreateReply();
        if (reply is null) { return; }
        var refusal = property
            ? request.CreateError("org.freedesktop.DBus.Error.NotSupported", "The value change was refused.") : null;
        var host = node?.Host;
        string? sender = request.Sender;
        var transport = _bus;
        var consumer = _requestConsumer;
        if (host is null || node is null || action == ControlAction.None)
        {
            using (reply)
            using (refusal)
            {
                if (!property && reply.Append().Boolean(false)) { _ = Send(reply); }
                else { Error(request, "NotSupported", "The semantic action is unavailable."); }
            }
            return;
        }
        // The bus callback only admits/queues work. User handlers run in the application's existing managed turn.
        try
        {
            host.Application.Dispatcher.Post(async () =>
            {
                using (reply)
                using (refusal)
                {
                    bool accepted = false;
                    if (!_disposed && ReferenceEquals(_bus, transport) && sender is not null &&
                        _consumers.TryGetValue(sender, out var current) && ReferenceEquals(current, consumer))
                    {
                        try { accepted = await node.ActionAsync(action, value); }
                        catch (ObjectDisposedException) { }
                        catch (KeyNotFoundException) { }
                        catch (NotSupportedException) { }
                        catch (ArgumentException) when (action == ControlAction.SetValue) { }
                        catch (FormatException) when (action == ControlAction.SetValue) { }
                        catch (OverflowException) when (action == ControlAction.SetValue) { }
                    }
                    if (!ReferenceEquals(_bus, transport) || sender is null || !_consumers.ContainsKey(sender)) { return; }
                    if (property && !accepted)
                    {
                        if (refusal is not null) { _ = Send(refusal); }
                    }
                    else if (property || reply.Append().Boolean(accepted)) { _ = Send(reply); }
                    desktop.Wake.Wake();
                }
            });
        }
        catch (InvalidOperationException) when (host.IsRetiring || _disposed) { reply.Dispose(); refusal?.Dispose(); }
    }
}
