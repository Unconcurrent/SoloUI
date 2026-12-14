using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// https://flatpak.github.io/xdg-desktop-portal/docs/doc-org.freedesktop.portal.OpenURI.html
[SupportedOSPlatform("linux")]
internal static partial class PortalOpenUri
{
    internal static Result<DbusMessage, PlatformException> Create(Uri url, string token) =>
        url.IsFile ? CreateFile(url, token) : CreateRequest(url, token, -1);

    private static Result<DbusMessage, PlatformException> CreateRequest(Uri url, string token, int descriptor)
    {
        var created = DbusMessage.CreateCall("org.freedesktop.portal.Desktop\0"u8, "/org/freedesktop/portal/desktop\0"u8,
            "org.freedesktop.portal.OpenURI\0"u8, descriptor >= 0 ? "OpenFile\0"u8 : "OpenURI\0"u8);
        if (!created.IsSuccess)
        {
            return created;
        }

        var message = created.Value;
        bool transferred = false;
        try
        {
            var writer = message.Append();
            if (!writer.String(string.Empty) || !(descriptor >= 0 ? writer.UnixDescriptor(descriptor) : writer.String(url.AbsoluteUri))
                || !writer.Open('a', "{sv}\0"u8, out var options))
            {
                return Failure();
            }

            try
            {
                if (!PortalOptions.String(ref options, "handle_token", token) || !writer.Close(ref options))
                {
                    return Failure();
                }

                transferred = true;
                return new(message);
            }
            finally
            {
                if (options.IsOpen)
                {
                    writer.Abandon(ref options);
                }
            }
        }
        finally
        {
            if (!transferred)
            {
                message.Dispose();
            }
        }
    }

    private static Result<DbusMessage, PlatformException> Failure() =>
        new(new PlatformException("The portal URL request could not be written."));
}
