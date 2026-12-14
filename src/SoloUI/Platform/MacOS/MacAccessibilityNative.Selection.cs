using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static partial class MacAccessibilityNative
{
    private static bool SelectionTarget(MacAccessibleNode node, ControlDescription description, string method) =>
        node.IsControl && !node.IsRetired && description.Records is IControlRecordSelection &&
        ReferenceEquals(description.Records, node.Control) && !ReferenceEquals(description.Records.SourceIdentity, node.Control) &&
        node.Enabled(description) && description.State.HasFlag(ControlDescriptionState.Visible) &&
        description.State.HasFlag(ControlDescriptionState.MultipleSelection) &&
        (method == "setAccessibilitySelectedRows:" ? description.Role is ControlRole.Table or ControlRole.Tree
            : description.Role == ControlRole.List);

    [UnmanagedCallersOnly]
    private static void SetSelection(nint self, nint command, nint value)
    {
        if (IsMainThread() == 0 || !_nodes.TryGetValue(self, out var node) || node.IsRetired || !node.IsControl ||
            node.Control is not IControlRecordSelection owner) { return; }
        // Query describes the receiver, which can already call application code.
        var expected = owner.Revision;
        Query(self, (owner, expected, command, value), static (target, call) =>
            ReplaceSelection(target, call.owner, call.expected, _names[call.command], call.value), false);
    }

    private static bool ReplaceSelection(MacAccessibleNode node, IControlRecordSelection owner,
        RecordSelectionRevision expected, string method, nint array)
    {
        if (!SupportsProperty(method, node, node.Describe()) || array == 0 ||
            Boolean(array, Selector("isKindOfClass:"), Class("NSArray")) == 0) { return false; }
        nint count = Get(array, Selector("count"));
        if (count < 0 || count > Array.MaxLength) { return false; }
        var keys = new long[(int)count];
        for (int i = 0; i < keys.Length; i++)
        {
            nint handle = Get(array, Selector("objectAtIndex:"), (nuint)i);
            if (!_nodes.TryGetValue(handle, out var row) || !row.IsRow || row.Key is not { } key || row.IsRetired ||
                row.Server != node.Server || row.Control != node.Control || !row.TryDescribe(out var item) ||
                !row.Enabled(item) || !item.State.HasFlag(ControlDescriptionState.Visible) ||
                !row.CanAct(ControlAction.AddSelection, item)) { return false; }
            keys[i] = key;
        }

        if (owner.Revision != expected) { return false; }
        var operation = node.Server.Surface.InvokeAccessibilityAction(node.Control, () =>
            new(owner.ReplaceSelection(keys, expected, () =>
                node.TryDescribe(out var description) && SelectionTarget(node, description, method))));
        if (operation.IsCompleted) { return operation.GetAwaiter().GetResult(); }
        node.Server.Host.Application.Dispatcher.Post(async () => { _ = await operation; });
        return true;
    }
}
