using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Variant = System.Runtime.InteropServices.Marshalling.ComVariant;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    private static ReadOnlySpan<int> ControlTypes =>
    [50025, 50026, 50020, 50006, 50000, 50002, 50013, 50004, 50003, 50008, 50036,
        50023, 50007, 50029, 50029, 50024, 50015, 50016, 50012, 50014, 50018, 50019,
        50009, 50011, 50032, 50032, 50021, 50017, 50038, 50030, 50005, 50022, 50001];

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Options(nint self, int* value)
    {
        if (value == null) { return InvalidArgument; }
        *value = 0x22; // ServerSideProvider | UseComThreading: standard COM marshaling returns calls to the owning STA.
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Pattern(nint self, int pattern, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            int kind = PatternKind(node.Describe(), pattern);
            return kind < 0 ? 0 : node.Export(kind);
        }, out *value);
    }

    private static int PatternKind(ControlDescription description, int pattern) => pattern switch
    {
        10000 when (description.Actions & ControlAction.Invoke) != 0 => Invoke,
        10001 when description.Records is not null => Selection,
        10002 when description.Role is ControlRole.Edit or ControlRole.ComboBox || description.Value is not null => Value,
        10003 when description.Range.HasValue => Range,
        10005 when (description.Actions & (ControlAction.Expand | ControlAction.Collapse)) != 0 => Expand,
        10010 when (description.Actions & ControlAction.Select) != 0 => SelectionItem,
        10015 when (description.Actions & ControlAction.Toggle) != 0 => Toggle,
        10019 when description.Records is not null => Container,
        10020 when (description.Actions & ControlAction.ScrollIntoView) != 0 => Virtual,
        _ => -1,
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Property(nint self, int property, Variant* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => ReadProperty(node, property), out *value);
    }

    private static Variant ReadProperty(WindowsAccessibleNode node, int property)
    {
        var description = node.Describe();
        return property switch
        {
            30003 => Variant.Create((uint)description.Role < (uint)ControlTypes.Length ? ControlTypes[(int)description.Role] : 50025),
            30005 => Variant.Create(description.Name ?? ""),
            30008 => Variant.Create(Has(description, ControlDescriptionState.Focused)),
            30009 => Variant.Create(Has(description, ControlDescriptionState.Focusable)),
            30010 => Variant.Create(Has(description, ControlDescriptionState.Enabled)),
            30011 => Variant.Create(node.Key?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? node.Control.Name),
            30012 => Variant.Create(node.Control.GetType().Name),
            30013 => Variant.Create(node.Control.ToolTipText ?? ""),
            30016 or 30017 => Variant.Create(description.Role != ControlRole.Decorative),
            30019 => Variant.Create(Has(description, ControlDescriptionState.Password)),
            30020 when node.IsRoot => Variant.Create((int)node.Server.Surface.Handle),
            30022 => Variant.Create(Has(description, ControlDescriptionState.Offscreen)),
            30024 => Variant.Create("SoloUI"),
            30026 => Variant.Create(Has(description, ControlDescriptionState.Busy) ? "Busy" : ""),
            _ => default,
        };
    }

    private static bool Has(ControlDescription description, ControlDescriptionState state) => (description.State & state) != 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int HostProvider(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => node.IsRoot ? node.Server.ExportHostProvider() : 0, out *value, identity: true);
    }

    internal static nint HostProviderForWindow(nint window)
    {
        Marshal.ThrowExceptionForHR(UiaHostProviderFromHwnd(window, out nint provider));
        return provider;
    }

    [LibraryImport("uiautomationcore.dll")]
    private static partial int UiaHostProviderFromHwnd(nint window, out nint provider);
    [LibraryImport("uiautomationcore.dll")]
    internal static partial nint UiaReturnRawElementProvider(nint window, nuint wParam, nint lParam, nint provider);
}
