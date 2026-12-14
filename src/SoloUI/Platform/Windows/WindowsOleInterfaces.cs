using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace SoloUI.Platform.Windows;

[GeneratedComInterface]
[Guid("00000122-0000-0000-C000-000000000046")]
internal unsafe partial interface IOleDropTarget
{
    [PreserveSig]
    int DragEnter(nint data, uint keys, Win32.Point point, uint* effect);

    [PreserveSig]
    int DragOver(uint keys, Win32.Point point, uint* effect);

    [PreserveSig]
    int DragLeave();

    [PreserveSig]
    int Drop(nint data, uint keys, Win32.Point point, uint* effect);
}

[GeneratedComInterface]
[Guid("00000121-0000-0000-C000-000000000046")]
internal partial interface IOleDropSource
{
    [PreserveSig]
    int QueryContinueDrag(int escape, uint state);

    [PreserveSig]
    int GiveFeedback(uint effect);
}

[GeneratedComInterface]
[Guid("0000010E-0000-0000-C000-000000000046")]
internal unsafe partial interface IOleDataObject
{
    [PreserveSig]
    int GetData(WindowsOle.Format* format, WindowsOle.Medium* medium);

    [PreserveSig]
    int GetDataHere(WindowsOle.Format* format, WindowsOle.Medium* medium);

    [PreserveSig]
    int QueryGetData(WindowsOle.Format* format);

    [PreserveSig]
    int GetCanonicalFormatEtc(WindowsOle.Format* format, WindowsOle.Format* canonical);

    [PreserveSig]
    int SetData(WindowsOle.Format* format, WindowsOle.Medium* medium, int release);

    [PreserveSig]
    int EnumFormatEtc(uint direction, nint* result);

    [PreserveSig]
    int DAdvise(WindowsOle.Format* format, uint flags, nint sink, uint* connection);

    [PreserveSig]
    int DUnadvise(uint connection);

    [PreserveSig]
    int EnumDAdvise(nint* result);
}
