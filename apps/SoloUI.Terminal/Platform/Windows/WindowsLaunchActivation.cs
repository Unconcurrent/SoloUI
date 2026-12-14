using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.Windows;

internal static partial class WindowsLaunchActivation
{
    internal static void ShareForeground(SafePipeHandle pipe)
    {
        if (GetNamedPipeServerProcessId(pipe, out uint processId)) { _ = AllowSetForegroundWindow(processId); }
    }

    internal static async ValueTask<(WindowsTerminalHost Host, long Input, long Output)> AcceptConsoleAsync(SafePipeHandle pipe,
        DelegatedConsole request)
    {
        if (!GetNamedPipeClientProcessId(pipe, out uint processId)) { throw Error("Identify the console handoff sender"); }
        using var sender = OpenProcess(0x0040, false, processId);
        if (sender.IsInvalid) { throw Error("Open the console handoff sender"); }
        nint current = GetCurrentProcess();
        nint peer = sender.DangerousGetHandle();
        using var signal = new SafeFileHandle(Duplicate(peer, checked((nint)request.Signal), current), true);
        using var reference = new SafeFileHandle(Duplicate(peer, checked((nint)request.Reference), current), true);
        using var server = new SafeFileHandle(Duplicate(peer, checked((nint)request.Server), current), true);
        using var client = new SafeFileHandle(Duplicate(peer, checked((nint)request.Client), current), true);
        var host = WindowsTerminalHost.Accept(signal.DangerousGetHandle(), reference.DangerousGetHandle(),
            server.DangerousGetHandle(), client.DangerousGetHandle(), out nint input, out nint output);
        using var localInput = new SafeFileHandle(input, true);
        using var localOutput = new SafeFileHandle(output, true);
        nint sentInput = 0;
        try
        {
            sentInput = Duplicate(current, input, peer);
            nint sentOutput = Duplicate(current, output, peer);
            return (host, sentInput.ToInt64(), sentOutput.ToInt64());
        }
        catch
        {
            if (sentInput != 0 && DuplicateHandle(peer, sentInput, current, out nint retired, 0, false, 3))
            {
                using var close = new SafeFileHandle(retired, true);
            }
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static nint Duplicate(nint source, nint handle, nint destination)
    {
        if (!DuplicateHandle(source, handle, destination, out var copy, 0, false, 2))
        {
            throw Error("Duplicate a console handoff handle");
        }
        return copy;
    }

    private static Win32Exception Error(string operation) => new(Marshal.GetLastPInvokeError(), operation);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeFileHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateHandle(nint source, nint handle, nint destination, out nint copy, uint access,
        [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
