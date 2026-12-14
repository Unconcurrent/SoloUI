using System.Globalization;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

// X11 portal parent IDs name an existing client window; no foreign-object
// export is needed. The owning interaction still uses the same lifetime token.
internal sealed class X11PortalParent(uint window) : ILinuxPortalParent
{
    public bool Ready => true;

    public string Identifier { get; } = "x11:" + window.ToString("x", CultureInfo.InvariantCulture);

    public PlatformException? Failure => null;

    public void Dispose()
    {
    }
}
