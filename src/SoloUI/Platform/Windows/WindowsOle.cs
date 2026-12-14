using System.Runtime.InteropServices;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsOle
{
    internal const ushort UnicodeText = 13;
    internal const ushort FileDrop = 15;
    internal const int Drop = 0x00040100;
    internal const int Cancel = 0x00040101;
    internal const int DefaultCursors = 0x00040102;
    internal const int InvalidPointer = unchecked((int)0x80004003);
    internal const int InvalidFormat = unchecked((int)0x80040064);
    internal const int AdviseUnsupported = unchecked((int)0x80040003);
    internal const int Unimplemented = unchecked((int)0x80004001);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Format
    {
        internal ushort Id;
        internal nint TargetDevice;
        internal uint Aspect;
        internal int Index;
        internal uint Medium;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Medium
    {
        internal uint Type;
        internal nint Memory;
        internal nint ReleaseObject;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DropFiles
    {
        internal uint Offset;
        internal Win32.Point Position;
        internal int NonClient;
        internal int Wide;
    }

    internal static Format HGlobal(ushort id) => new() { Id = id, Aspect = 1, Index = -1, Medium = 1 };

    internal static bool Offers(nint data, ushort id)
    {
        var format = HGlobal(id);
        return ((delegate* unmanaged[Stdcall]<nint, Format*, int>)WindowsCom.Method(data, 5))(data, &format) >= 0;
    }

    internal static KeyModifiers Modifiers(uint keys) =>
        ((keys & 8) != 0 ? KeyModifiers.Control : 0) | ((keys & 4) != 0 ? KeyModifiers.Shift : 0) |
        ((keys & 32) != 0 ? KeyModifiers.Alt : 0);

    internal static DragEffects Suggested(DragEffects allowed, KeyModifiers modifiers)
    {
        var preferred = modifiers switch
        {
            KeyModifiers.Control | KeyModifiers.Shift => DragEffects.Link,
            KeyModifiers.Alt => DragEffects.Link,
            KeyModifiers.Control => DragEffects.Copy,
            KeyModifiers.Shift => DragEffects.Move,
            _ => DragEffects.None,
        };
        return preferred & allowed;
    }

    [LibraryImport("ole32.dll")]
    internal static partial int RegisterDragDrop(nint window, nint target);

    [LibraryImport("ole32.dll")]
    internal static partial int RevokeDragDrop(nint window);

    [LibraryImport("ole32.dll")]
    internal static partial int DoDragDrop(nint data, nint source, uint allowed, out uint effect);

    [LibraryImport("ole32.dll")]
    internal static partial void ReleaseStgMedium(ref Medium medium);

    [LibraryImport("shell32.dll")]
    internal static partial int SHCreateStdEnumFmtEtc(uint count, Format* formats, nint* result);

    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW")]
    internal static partial uint DragQueryFile(nint drop, uint index, char* text, uint length);
}
