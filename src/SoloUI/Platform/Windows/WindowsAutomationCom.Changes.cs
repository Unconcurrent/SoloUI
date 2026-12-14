using System.Drawing;
using System.Runtime.InteropServices;
using Variant = System.Runtime.InteropServices.Marshalling.ComVariant;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    internal static void Changed(WindowsAccessibleNode node, ControlDescription before, ControlDescription after, bool structure)
    {
        nint pointer = node.ExistingReference();
        if (pointer == 0) { return; }
        try
        {
            Change(pointer, 30005, before.Name, after.Name);
            Change(pointer, 30045, before.Value ?? "", after.Value ?? ""); // Value.Value
            Change(pointer, 30008, Has(before, ControlDescriptionState.Focused), Has(after, ControlDescriptionState.Focused));
            Change(pointer, 30009, Has(before, ControlDescriptionState.Focusable), Has(after, ControlDescriptionState.Focusable));
            Change(pointer, 30010, Has(before, ControlDescriptionState.Enabled), Has(after, ControlDescriptionState.Enabled));
            Change(pointer, 30022, Has(before, ControlDescriptionState.Offscreen), Has(after, ControlDescriptionState.Offscreen));
            Change(pointer, 30086, Has(before, ControlDescriptionState.Mixed) ? 2 : Has(before, ControlDescriptionState.Checked) ? 1 : 0,
                Has(after, ControlDescriptionState.Mixed) ? 2 : Has(after, ControlDescriptionState.Checked) ? 1 : 0); // Toggle.ToggleState
            Change(pointer, 30070, Has(before, ControlDescriptionState.Expanded) ? 1 : 0,
                Has(after, ControlDescriptionState.Expanded) ? 1 : 0);
            if (before.Range is { } oldRange && after.Range is { } newRange)
            { Change(pointer, 30047, oldRange.Value, newRange.Value); }
            Change(pointer, 30079, Has(before, ControlDescriptionState.Selected), Has(after, ControlDescriptionState.Selected));
            if (Has(before, ControlDescriptionState.Selected) != Has(after, ControlDescriptionState.Selected))
            {
                var records = node.Control.Describe().Records;
                if (node.Key is null || records is null || !node.Server.SelectionWasNotified(node.Control, records))
                {
                    _ = UiaRaiseAutomationEvent(pointer, !Has(after, ControlDescriptionState.Selected) ? 20011
                        : records?.SelectedCount > 1 ? 20010 : 20012);
                }
            }
            if (Has(after, ControlDescriptionState.Focused) && !Has(before, ControlDescriptionState.Focused))
            { _ = UiaRaiseAutomationEvent(pointer, 20005); }
            if (structure) { _ = UiaRaiseStructureChangedEvent(pointer, 2, null, 0); }
        }
        finally { _ = Drop(pointer); }
    }

    internal static void BoundsChanged(WindowsAccessibleNode node, RectangleF before, RectangleF after)
    {
        if (before == after) { return; }
        nint pointer = node.ExistingReference();
        if (pointer == 0) { return; }
        try
        {
            using var oldValue = BoundsVariant(before);
            using var newValue = BoundsVariant(after);
            _ = PropertyEvents.Raise(pointer, 30001, oldValue, newValue);
        }
        finally { _ = Drop(pointer); }
    }

    private static Variant BoundsVariant(RectangleF bounds) => Variant.CreateRaw(VarEnum.VT_ARRAY | VarEnum.VT_R8,
        NativeArray<double>(5, [bounds.X, bounds.Y, bounds.Width, bounds.Height]));

    private static void Change<T>(nint pointer, int property, T before, T after) where T : notnull
    {
        if (EqualityComparer<T>.Default.Equals(before, after)) { return; }
        using var oldValue = Variant.Create(before);
        using var newValue = Variant.Create(after);
        _ = PropertyEvents.Raise(pointer, property, oldValue, newValue);
    }

    internal static void SelectionEvent(WindowsAccessibleNode node, int eventId)
    {
        nint pointer = node.Export();
        try { _ = UiaRaiseAutomationEvent(pointer, eventId); }
        finally { _ = Drop(pointer); }
    }

    internal static int Disconnect(nint pointer)
    {
        // The queued operation owns one reference. No remaining native consumer means no UIA resource to disconnect.
        lock (Node(pointer).Server.Gate) { if (Owner(pointer)->References == 1) { return 0; } }
        return UiaDisconnectProvider(pointer);
    }

    [LibraryImport("uiautomationcore.dll")]
    private static partial int UiaRaiseAutomationEvent(nint provider, int eventId);

    // Windows passes both VARIANTs by value. Resolve this Windows-only ABI when the first change is raised.
    private static class PropertyEvents
    {
        private static readonly nint _module = NativeLibrary.Load("uiautomationcore.dll",
            typeof(WindowsAutomationCom).Assembly, DllImportSearchPath.System32);

        internal static readonly delegate* unmanaged[Stdcall]<nint, int, Variant, Variant, int> Raise =
            (delegate* unmanaged[Stdcall]<nint, int, Variant, Variant, int>)NativeLibrary.GetExport(
                _module, "UiaRaiseAutomationPropertyChangedEvent");
    }

    [LibraryImport("uiautomationcore.dll")]
    private static partial int UiaRaiseStructureChangedEvent(nint provider, int change, int* runtimeId, int length);
    [LibraryImport("uiautomationcore.dll")]
    private static partial int UiaDisconnectProvider(nint provider);
}
