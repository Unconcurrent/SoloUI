namespace SoloUI.Platform.Linux;

internal interface ILinuxWindow : IPlatformWindow
{
    ILinuxDesktop Desktop { get; }
    bool IsDisposed { get; }
    Result<ILinuxPortalParent, PlatformException> ExportPortalParent();
}
