using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.Unix;

internal static partial class LinuxUpdateLaunch
{
    private const int _setFlags = 2;
    private const int _sharedNonblocking = 1 | 4;
    private const int _stdin = 0;
    private const int _closeOnExec = 0x80000;
    private const int _wouldBlock = 11;

    internal static SafeFileHandle? TrySharedLock(string path)
    {
        int descriptor = Open(path, _closeOnExec);
        if (descriptor < 0) { throw new Win32Exception(Marshal.GetLastPInvokeError()); }
        var handle = new SafeFileHandle(descriptor, ownsHandle: true);
        if (LockDescriptor(descriptor, _sharedNonblocking) == 0) { return handle; }
        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        if (error != _wouldBlock) { throw new Win32Exception(error); }
        return null;
    }

    internal static unsafe void EnterHelper(SafeFileHandle input, string helperPath)
    {
        int descriptor = checked((int)input.DangerousGetHandle());
        if (DuplicateDescriptor(descriptor, _stdin) < 0 || SetDescriptorFlags(_stdin, _setFlags, 0) < 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        fixed (byte* executable = "/usr/bin/pkexec\0"u8)
        fixed (byte* noAgent = "--disable-internal-agent\0"u8)
        fixed (byte* helper = Encoding.UTF8.GetBytes(helperPath + '\0'))
        {
            byte** arguments = stackalloc byte*[4] { executable, noAgent, helper, null };
            _ = Exec(executable, arguments);
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    internal static unsafe void EnterUserHelper(string helperPath, string packagePath)
    {
        fixed (byte* executable = "/usr/bin/bash\0"u8)
        fixed (byte* helper = Encoding.UTF8.GetBytes(helperPath + '\0'))
        fixed (byte* scope = "--user\0"u8)
        fixed (byte* package = Encoding.UTF8.GetBytes(packagePath + '\0'))
        {
            byte** arguments = stackalloc byte*[5] { executable, helper, scope, package, null };
            _ = Exec(executable, arguments);
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [LibraryImport("libc", EntryPoint = "dup2", SetLastError = true)]
    private static partial int DuplicateDescriptor(int source, int destination);

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static partial int SetDescriptorFlags(int descriptor, int command, int flags);

    [LibraryImport("libc", EntryPoint = "execv", SetLastError = true)]
    private static unsafe partial int Exec(byte* executable, byte** arguments);

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "flock", SetLastError = true)]
    private static partial int LockDescriptor(int descriptor, int operation);
}
