using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace SoloUI.Platform.Linux;

internal static unsafe partial class PortalOpenUri
{
    private static Result<DbusMessage, PlatformException> CreateFile(Uri url, string token)
    {
        if (!LinuxFileUri.TryGetPath(url.AbsoluteUri, out string path))
        {
            return new(new PlatformException("The file URL must name an absolute local path."));
        }

        byte[] encoded = Encoding.UTF8.GetBytes(path + '\0');
        int descriptor;
        fixed (byte* name = encoded)
        {
            // Read only, close-on-exec and nonblocking: opening a pipe/device
            // URL must not block the UI thread while waiting for another peer.
            descriptor = LinuxFileOpenNative.Open(name, 0x80000 | 0x800);
        }

        if (descriptor < 0)
        {
            return new(new PlatformException("The file URL could not be opened.",
                new Win32Exception(Marshal.GetLastPInvokeError())));
        }

        try
        {
            // libdbus duplicates an appended Unix FD into its message, whose
            // queued copy retains it independently of this local descriptor.
            return CreateRequest(url, token, descriptor);
        }
        finally
        {
            _ = LinuxPollNative.Close(descriptor);
        }
    }
}
