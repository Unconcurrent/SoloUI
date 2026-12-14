using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.MacOS;

[SupportedOSPlatform("macos")]
internal static partial class MacLaunchElection
{
    private const int _readWrite = 2;
    private const int _nonBlocking = 0x4;
    private const int _exclusiveLock = 0x20;
    private const int _noFollow = 0x100;
    private const int _closeOnExec = 0x01000000;
    private const int _noEntry = 2;
    private const int _wouldBlock = 35;

    internal static LaunchListenerState TryAcquire(string socketPath, out SafeFileHandle? lease)
    {
        lease = null;
        var path = socketPath + ".lock";
        int descriptor = OpenLock(path);
        int error = Marshal.GetLastPInvokeError();
        if (descriptor < 0 && error == _noEntry)
        {
            // Keep the inode across owners. Removing the file could let two owners lock different inodes.
            try
            {
                using var creation = new FileStream(path, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                });
            }
            catch (IOException) { } // Another process may have created the file first.
            descriptor = OpenLock(path);
            error = Marshal.GetLastPInvokeError();
        }
        if (descriptor < 0)
        {
            return error == _wouldBlock ? LaunchListenerState.Occupied : LaunchListenerState.Unavailable;
        }
        lease = new SafeFileHandle(descriptor, ownsHandle: true);
        return LaunchListenerState.Listening;
    }

    private static int OpenLock(string path) => Open(path, _readWrite | _exclusiveLock | _nonBlocking | _noFollow | _closeOnExec);

    // No O_CREAT here, so Darwin's variadic open requires only its two fixed arguments.
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);
}
