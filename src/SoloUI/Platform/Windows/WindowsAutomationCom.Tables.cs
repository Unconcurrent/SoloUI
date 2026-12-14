using Variant = System.Runtime.InteropServices.Marshalling.ComVariant;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    // UIAutomationCore.h defines separate IUnknown-based interfaces, not a fragment inheritance hierarchy.
    private static Interface[] CreateInterfaces() =>
    [
        new(new("d6dd68d1-86fd-4332-8666-9abedea2d24c"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&Options,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, nint*, int>)&Pattern,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, Variant*, int>)&Property,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&HostProvider)),
        new(new("f7063da8-8359-439c-9297-bbc5299a7d87"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int, nint*, int>)&Navigate,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&RuntimeId,
            (nint)(delegate* unmanaged[Stdcall]<nint, AutomationRect*, int>)&Bounds,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&EmbeddedRoots,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&Focus,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&FragmentRoot)),
        new(new("620ce2a5-ab8f-40a9-86cb-de3c75599b58"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, double, double, nint*, int>)&FromPoint,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&GetFocus)),
        new(new("54fcb24b-e18e-47a2-b4d3-eccbe77599a2"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&InvokeAction)),
        new(new("c7935180-6fb3-4201-b174-7df73adbf64a"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, char*, int>)&SetTextValue,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&TextValue,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&IsReadOnly)),
        new(new("56d00bd0-c4f4-433c-a836-1a52a57e0892"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&ToggleAction,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&ToggleState)),
        new(new("fb8b03af-3bdf-48d4-bd36-1a65793be168"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&GetSelection,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&MultipleSelection,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&SelectionRequired)),
        new(new("2acad808-b2d4-452d-a407-91ff1ad167b2"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&SelectAction,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&AddSelectionAction,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&RemoveSelectionAction,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&IsSelected,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&SelectionContainer)),
        new(new("cb98b665-2d35-4fac-ad35-f3c60d0c0b8b"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&RealizeAction)),
        new(new("e747770b-39ce-4382-ab30-d8fb3f336f24"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, Variant, nint*, int>)&FindItem)),
        new(new("36dc7aef-33e6-4691-afe1-2be7274b3d33"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, double, int>)&SetRangeValue,
            (nint)(delegate* unmanaged[Stdcall]<nint, double*, int>)&RangeValue,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&IsReadOnly,
            (nint)(delegate* unmanaged[Stdcall]<nint, double*, int>)&RangeMaximum,
            (nint)(delegate* unmanaged[Stdcall]<nint, double*, int>)&RangeMinimum,
            (nint)(delegate* unmanaged[Stdcall]<nint, double*, int>)&RangeLargeChange,
            (nint)(delegate* unmanaged[Stdcall]<nint, double*, int>)&RangeSmallChange)),
        new(new("d847d3a5-cab0-4a98-8c32-ecb45c59ad24"), Table(
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&ExpandAction,
            (nint)(delegate* unmanaged[Stdcall]<nint, int>)&CollapseAction,
            (nint)(delegate* unmanaged[Stdcall]<nint, int*, int>)&ExpansionState)),
    ];
}
