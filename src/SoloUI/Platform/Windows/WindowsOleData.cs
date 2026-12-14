using System.Runtime.InteropServices.Marshalling;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

[GeneratedComClass]
internal sealed unsafe partial class WindowsOleData(DragData payload) : IOleDataObject
{
    private ushort FormatId => payload.HasFiles ? WindowsOle.FileDrop : WindowsOle.UnicodeText;

    public int GetData(WindowsOle.Format* format, WindowsOle.Medium* medium)
    {
        if (medium == null)
        {
            return WindowsOle.InvalidPointer;
        }

        *medium = default;
        var hr = QueryGetData(format);
        if (hr < 0)
        {
            return hr;
        }

        var memory = payload.Files is { } files ? AllocateFiles(files) : WindowsServices.AllocateText(payload.Text ?? "");
        if (memory == 0)
        {
            return unchecked((int)0x8007000e);
        }

        *medium = new WindowsOle.Medium { Type = 1, Memory = memory };
        return 0;
    }

    public int GetDataHere(WindowsOle.Format* format, WindowsOle.Medium* medium) => WindowsOle.Unimplemented;

    public int QueryGetData(WindowsOle.Format* format)
    {
        if (format == null)
        {
            return WindowsOle.InvalidPointer;
        }

        return payload.Toolbox is null && format->Id == FormatId && format->Aspect == 1 &&
            format->Index == -1 && (format->Medium & 1) != 0
            ? 0 : WindowsOle.InvalidFormat;
    }

    public int GetCanonicalFormatEtc(WindowsOle.Format* format, WindowsOle.Format* canonical)
    {
        if (canonical == null || format == null)
        {
            return WindowsOle.InvalidPointer;
        }

        *canonical = *format;
        canonical->TargetDevice = 0;
        return 0x00040130; // DATA_S_SAMEFORMATETC
    }

    public int SetData(WindowsOle.Format* format, WindowsOle.Medium* medium, int release) => WindowsOle.Unimplemented;

    public int EnumFormatEtc(uint direction, nint* result)
    {
        if (result == null)
        {
            return WindowsOle.InvalidPointer;
        }

        *result = 0;
        if (payload.Toolbox is not null) { return WindowsOle.Unimplemented; }
        var format = WindowsOle.HGlobal(FormatId);
        return direction == 1 ? WindowsOle.SHCreateStdEnumFmtEtc(1, &format, result) : WindowsOle.Unimplemented;
    }

    public int DAdvise(WindowsOle.Format* format, uint flags, nint sink, uint* connection) => WindowsOle.AdviseUnsupported;
    public int DUnadvise(uint connection) => WindowsOle.AdviseUnsupported;
    public int EnumDAdvise(nint* result) => WindowsOle.AdviseUnsupported;

    private static nint AllocateFiles(IReadOnlyList<string> files)
    {
        var length = 1;
        foreach (var file in files)
        {
            length = checked(length + file.Length + 1);
        }

        var memory = Win32.GlobalAlloc(2, checked((nuint)sizeof(WindowsOle.DropFiles) + (2 * (nuint)length)));
        var data = memory == 0 ? 0 : Win32.GlobalLock(memory);
        if (data == 0)
        {
            _ = Win32.GlobalFree(memory);
            return 0;
        }

        *(WindowsOle.DropFiles*)data = new WindowsOle.DropFiles { Offset = (uint)sizeof(WindowsOle.DropFiles), Wide = 1 };
        var text = new Span<char>((void*)(data + sizeof(WindowsOle.DropFiles)), length);
        foreach (var file in files)
        {
            file.AsSpan().CopyTo(text);
            text[file.Length] = '\0';
            text = text[(file.Length + 1)..];
        }

        text[0] = '\0';
        _ = Win32.GlobalUnlock(memory);
        return memory;
    }

    internal static DragData? Read(nint data, bool files)
    {
        var format = WindowsOle.HGlobal(files ? WindowsOle.FileDrop : WindowsOle.UnicodeText);
        WindowsOle.Medium medium = default;
        if (((delegate* unmanaged[Stdcall]<nint, WindowsOle.Format*, WindowsOle.Medium*, int>)WindowsCom.Method(data, 3))(
            data, &format, &medium) < 0)
        {
            return null;
        }

        try
        {
            if (medium.Type != 1 || medium.Memory == 0)
            {
                return null;
            }

            return files ? ReadFiles(medium.Memory) :
                WindowsServices.ReadText(medium.Memory) is { } text ? new DragData(text) : null;
        }
        finally
        {
            WindowsOle.ReleaseStgMedium(ref medium);
        }
    }

    private static DragData? ReadFiles(nint drop)
    {
        var count = WindowsOle.DragQueryFile(drop, uint.MaxValue, null, 0);
        if (count is 0 or > int.MaxValue)
        {
            return null;
        }

        var result = new string[count];
        for (uint index = 0; index < count; index++)
        {
            var length = WindowsOle.DragQueryFile(drop, index, null, 0);
            if (length is 0 or > 32767)
            {
                return null;
            }

            var path = new char[length + 1];
            fixed (char* buffer = path)
            {
                if (WindowsOle.DragQueryFile(drop, index, buffer, length + 1) != length)
                {
                    return null;
                }
            }

            var value = new string(path.AsSpan(0, (int)length));
            if (!Path.IsPathFullyQualified(value))
            {
                return null;
            }

            result[index] = value;
        }

        return new DragData(result);
    }
}
