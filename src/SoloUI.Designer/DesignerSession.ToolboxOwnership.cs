using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private HashSet<Control>? ReadToolboxOwnership(Control root, HashSet<Control>? admitted, Window? window)
    {
        try { return ReadToolboxGraph(root, admitted, window); }
        catch (Exception failure) when (failure is not OutOfMemoryException) { return null; }
    }

    private HashSet<Control>? ReadToolboxGraph(Control root, HashSet<Control>? admitted, Window? window)
    {
        var controls = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<Control>();
        pending.Push(root);
        while (pending.TryPop(out var control))
        {
            if (!controls.Add(control)) { continue; }
            if (!IsToolboxOwnedControl(control, admitted, window)) { return null; }
            foreach (var child in control.Children) { pending.Push(child); }
            // These runtime-owned slots apply even when supplied metadata omits them.
            if (control.ToolTip is { } tip) { pending.Push(tip); }
            if (control is MenuItem { Submenu: { } menu }) { pending.Push(menu); }
            if (control is VirtualItemsView view)
            {
                foreach (var detached in view.DetachedGeneratedControls) { pending.Push(detached); }
            }
            ReadToolboxOwnedRelations(control, pending);
        }
        foreach (var control in controls)
        {
            if (!HasToolboxLogicalOwner(control, controls) || control != root && !HasToolboxGraphParent(control, controls))
            {
                return null;
            }
        }
        return controls;
    }

    private static bool HasToolboxLogicalOwner(Control control, HashSet<Control> controls) =>
        (control.LogicalToolTipOwner is not { } tipOwner || controls.Contains(tipOwner)) &&
        (control is not Menu { OwnerItem: { } menuOwner } || controls.Contains(menuOwner));

    private static bool HasToolboxGraphParent(Control control, HashSet<Control> controls) =>
        control.Parent is not { } parent || controls.Contains(parent) ||
        parent is ToolTipPopup tip && control.LogicalToolTipOwner == tip.HostOwner && controls.Contains(tip.HostOwner) ||
        control is Menu { OwnerItem: { } owner } menu && menu.ShowingPopup == parent && controls.Contains(owner);

    private bool IsToolboxOwnedControl(Control control, HashSet<Control>? admitted, Window? window) =>
        control is not Window && !control.IsDisposingOrDisposed && _document.Find(control) is null &&
        (control.Window is null || ReferenceEquals(control.Window, window)) &&
        (admitted?.Contains(control) == true || control.Attachment == 0 && (control.Parent is not null || control.ParentRevision == 0) ||
            control.Attachment == 1 && window is not null && ReferenceEquals(control.Window, window));

    private static void ReadToolboxOwnedRelations(Control owner, Stack<Control> pending)
    {
        for (DesignTable? table = owner.Design; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is IDesignItems items)
                {
                    int count = items.Count(owner);
                    for (int index = 0; index < count; index++)
                    {
                        if (items.ReadAt(owner, index) is Control child) { pending.Push(child); }
                    }
                }
                else if (member is IDesignContent { Kind: DesignContentKind.Slot } slot && slot.Read(owner) is Control child)
                {
                    pending.Push(child);
                }
            }
        }
    }

    private sealed record ToolboxPreviewOwnership(Control Root, HashSet<Control> Controls, int Attachment);
}
