using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed unsafe class WindowsFileDialog(WindowsWindow owner, FileDialogOptions options, bool save)
    : WindowsPlatform.NativeOperation
{
    private static readonly Guid _openClass = new("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7");
    private static readonly Guid _saveClass = new("c0b4e2f3-ba21-4773-8dba-335ec946eb8b");
    private static readonly Guid _openInterface = new("d57c7288-d4ad-4768-be02-9d969532d960");
    private static readonly Guid _saveInterface = new("84bccd23-5fde-4cdb-aea4-af64b83d78ab");
    private static readonly Guid _oleWindow = new("00000114-0000-0000-c000-000000000046");
    private static readonly Guid _shellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    private readonly TaskCompletionSource<Result<IReadOnlyList<string>, Exception>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private nint _dialog;
    private bool _cancelled;

    internal override WindowsSurface Owner => owner;
    internal override bool CancellationRequested => options.CancellationToken.IsCancellationRequested;
    internal override bool CanRun => base.CanRun && !CancellationRequested;
    internal ValueTask<Result<IReadOnlyList<string>, Exception>> Completion => new(_completion.Task);

    internal override void Run()
    {
        var hr = WindowsCom.CoCreateInstance(save ? _saveClass : _openClass, 0, 1, save ? _saveInterface : _openInterface, out _dialog);
        try
        {
            if (hr >= 0)
            {
                hr = Configure();
            }

            if (hr >= 0 && !_cancelled)
            {
                hr = ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(_dialog, 3))(_dialog, owner.Handle);
            }

            if (_cancelled || hr < 0)
            {
                _completion.SetResult(new(WindowsCom.Error("IFileDialog", _cancelled ? WindowsCom.Cancelled : hr)));
            }
            else
            {
                _completion.SetResult(ReadResults());
            }
        }
        finally
        {
            WindowsCom.Release(_dialog);
            _dialog = 0;
        }
    }

    internal override void CancelPending() => _completion.TrySetResult(new(new OperationCanceledException()));

    internal override void CancelActive()
    {
        if (_cancelled)
        {
            return;
        }

        _cancelled = true;
        if (_dialog != 0)
        {
            // Let the Shell process cancellation in its own turn when it has created the chooser HWND.
            var window = DialogWindow();
            if (window == 0 || Win32.PostMessage(window, 0x0010, 0, 0) == 0)
            {
                _ = ((delegate* unmanaged[Stdcall]<nint, int, int>)WindowsCom.Method(_dialog, 23))(_dialog, WindowsCom.Cancelled);
            }
        }
    }

    private nint DialogWindow()
    {
        if (WindowsCom.Query(_dialog, _oleWindow, out var oleWindow) < 0)
        {
            return 0;
        }

        try
        {
            nint window = 0;
            var hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(oleWindow, 3))(oleWindow, &window);
            return hr >= 0 ? window : 0;
        }
        finally
        {
            WindowsCom.Release(oleWindow);
        }
    }

    private int Configure()
    {
        uint nativeOptions = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)WindowsCom.Method(_dialog, 10))(_dialog, &nativeOptions);
        if (hr < 0)
        {
            return hr;
        }

        nativeOptions |= 0x40 | 0x800; // FOS_FORCEFILESYSTEM, FOS_PATHMUSTEXIST
        nativeOptions |= save ? 2u : 0x1000u; // FOS_OVERWRITEPROMPT or FOS_FILEMUSTEXIST
        nativeOptions |= options.AllowMultiple && !save ? 0x200u : 0;
        hr = ((delegate* unmanaged[Stdcall]<nint, uint, int>)WindowsCom.Method(_dialog, 9))(_dialog, nativeOptions);
        if (hr < 0 || (hr = SetText(17, options.Title)) < 0 ||
            (hr = SetText(15, options.SuggestedName)) < 0 || (hr = SetFilters()) < 0)
        {
            return hr;
        }

        return options.InitialDirectory is { } directory ? SetFolder(directory) : 0;
    }

    private int SetText(int slot, string? text)
    {
        if (text is null)
        {
            return 0;
        }

        fixed (char* ptr = text)
        {
            return ((delegate* unmanaged[Stdcall]<nint, char*, int>)WindowsCom.Method(_dialog, slot))(_dialog, ptr);
        }
    }

    private int SetFolder(string directory)
    {
        var hr = WindowsCom.SHCreateItemFromParsingName(directory, 0, in _shellItem, out var item);
        if (hr < 0)
        {
            return hr;
        }

        try
        {
            return ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(_dialog, 12))(_dialog, item);
        }
        finally
        {
            WindowsCom.Release(item);
        }
    }

    private int SetFilters()
    {
        var count = options.Filters.Count;
        if (count == 0)
        {
            return 0;
        }

        var specifications = new nint[checked(count * 2)];
        try
        {
            for (var index = 0; index < count; index++)
            {
                var filter = options.Filters[index];
                specifications[2 * index] = Marshal.StringToCoTaskMemUni(filter.Name);
                specifications[(2 * index) + 1] = Marshal.StringToCoTaskMemUni(string.Join(';', filter.Patterns));
            }

            fixed (nint* ptr = specifications)
            {
                return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(_dialog, 4))(
                    _dialog, (uint)count, ptr);
            }
        }
        finally
        {
            foreach (var ptr in specifications)
            {
                WindowsCom.CoTaskMemFree(ptr);
            }
        }
    }

    private Result<IReadOnlyList<string>, Exception> ReadResults()
    {
        nint result = 0;
        var multiple = options.AllowMultiple && !save;
        var slot = multiple ? 27 : 20;
        var hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(_dialog, slot))(_dialog, &result);
        if (hr < 0)
        {
            return new(WindowsCom.Error("IFileDialog result", hr));
        }

        try
        {
            if (multiple)
            {
                return ReadArray(result);
            }

            var single = ReadPath(result);
            return single.IsSuccess ? new Result<IReadOnlyList<string>, Exception>([single.Value]) : new(single.Error);
        }
        finally
        {
            WindowsCom.Release(result);
        }
    }

    private static Result<IReadOnlyList<string>, Exception> ReadArray(nint items)
    {
        uint count = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)WindowsCom.Method(items, 7))(items, &count);
        if (hr < 0 || count == 0)
        {
            return new(WindowsCom.Error("IShellItemArray.GetCount", hr < 0 ? hr : unchecked((int)0x80004005)));
        }

        var paths = new string[count];
        for (uint index = 0; index < count; index++)
        {
            nint item = 0;
            hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(items, 8))(items, index, &item);
            if (hr < 0)
            {
                return new(WindowsCom.Error("IShellItemArray.GetItemAt", hr));
            }

            try
            {
                var result = ReadPath(item);
                if (!result.IsSuccess)
                {
                    return new(result.Error);
                }

                paths[index] = result.Value;
            }
            finally
            {
                WindowsCom.Release(item);
            }
        }

        return new Result<IReadOnlyList<string>, Exception>(paths);
    }

    private static Result<string, Exception> ReadPath(nint item)
    {
        nint name = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(item, 5))(item, 0x80058000, &name);
        if (hr < 0)
        {
            return new(WindowsCom.Error("IShellItem.GetDisplayName", hr));
        }

        try
        {
            var path = Marshal.PtrToStringUni(name);
            return path is not null && Path.IsPathFullyQualified(path) ? new(path)
                : new(new PlatformException("The Windows file dialog returned no filesystem path."));
        }
        finally
        {
            WindowsCom.CoTaskMemFree(name);
        }
    }
}
