using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    private static int Action(nint self, ControlAction action) => Perform(self, node => node.Action(action));

    private static int Perform(nint self, Func<WindowsAccessibleNode, bool> perform)
    {
        int result = Read(self, node =>
        {
            bool enabled = Has(node.Describe(), ControlDescriptionState.Enabled);
            return (Admitted: perform(node), Enabled: enabled);
        }, out var outcome);
        return result < 0 ? result : outcome.Admitted ? 0 : outcome.Enabled ? unchecked((int)0x80131509) : Refused;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Focus(nint self) => Action(self, ControlAction.Focus);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int InvokeAction(nint self) => Action(self, ControlAction.Invoke);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ToggleAction(nint self) => Action(self, ControlAction.Toggle);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SelectAction(nint self) => Action(self, ControlAction.Select);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int AddSelectionAction(nint self) => Action(self, ControlAction.AddSelection);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RemoveSelectionAction(nint self) => Action(self, ControlAction.RemoveSelection);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RealizeAction(nint self) => Action(self, ControlAction.ScrollIntoView);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ExpandAction(nint self) => Action(self, ControlAction.Expand);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CollapseAction(nint self) => Action(self, ControlAction.Collapse);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetTextValue(nint self, char* value) => value == null ? InvalidArgument
        : Perform(self, node => node.Action(ControlAction.SetValue, new string(value)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int TextValue(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            var description = node.Describe();
            if (Has(description, ControlDescriptionState.Password)) { throw new UnauthorizedAccessException("The value is protected."); }
            return Marshal.StringToBSTR(description.Value ?? "");
        }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IsReadOnly(nint self, int* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => (node.Describe().Actions & ControlAction.SetValue) == 0 ? 1 : 0, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ToggleState(nint self, int* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            var description = node.Describe();
            return Has(description, ControlDescriptionState.Mixed) ? 2 : Has(description, ControlDescriptionState.Checked) ? 1 : 0;
        }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IsSelected(nint self, int* value) => ReadFlag(self, ControlDescriptionState.Selected, value);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MultipleSelection(nint self, int* value) => ReadFlag(self, ControlDescriptionState.MultipleSelection, value);

    private static int ReadFlag(nint self, ControlDescriptionState state, int* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => Has(node.Describe(), state) ? 1 : 0, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SelectionRequired(nint self, int* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => node.Describe().Role == ControlRole.TabList ? 1 : 0, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SelectionContainer(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            _ = node.Describe();
            var parent = node.Key.HasValue ? node.Control : node.Control.Parent;
            return parent is null ? 0 : node.Server.Node(parent).Export();
        }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ExpansionState(nint self, int* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => Has(node.Describe(), ControlDescriptionState.Expanded) ? 1 : 0, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetRangeValue(nint self, double value) => !double.IsFinite(value) ? InvalidArgument
        : Perform(self, node =>
        {
            if (node.Describe().Range is not { } range || value < range.Minimum || value > range.Maximum)
            { throw new ArgumentOutOfRangeException(nameof(value)); }
            return node.Action(ControlAction.SetValue, value.ToString("R", CultureInfo.InvariantCulture));
        });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeValue(nint self, double* value) => ReadRange(self, value, static range => range.Value);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeMaximum(nint self, double* value) => ReadRange(self, value, static range => range.Maximum);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeMinimum(nint self, double* value) => ReadRange(self, value, static range => range.Minimum);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeLargeChange(nint self, double* value) => ReadRange(self, value, static range => range.LargeChange);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeSmallChange(nint self, double* value) => ReadRange(self, value, static range => range.SmallChange);

    private static int ReadRange(nint self, double* value, Func<ControlValueRange, double> read)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => node.Describe().Range is { } range ? read(range)
            : throw new NotSupportedException("The control has no numeric range."), out *value);
    }
}
