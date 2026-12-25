using SoloUI.Platform.Linux;
using SoloUI.Platform.MacOS;
using SoloUI.Platform.Wayland;
using SoloUI.Platform.Windows;
using SoloUI.Platform.X11;

namespace SoloUI.Platform;

/// <summary>Chooses the native platform a public <see cref="Application"/> runs on (section 5).</summary>
internal static class PlatformSelection
{
    /// <summary>Creates the native platform of this system, or the reason none is available.</summary>
    /// <param name="request">The configured desktop backend request.</param>
    /// <returns>The platform, which the caller owns and disposes, or the failure <see cref="Application.Run(Window)"/> returns.</returns>
    internal static Result<IPlatform, PlatformException> CreateNative(DesktopBackend request)
    {
        if (OperatingSystem.IsWindows() && request is DesktopBackend.Auto or DesktopBackend.Windows)
        {
            return WindowsPlatform.Create();
        }

        if (OperatingSystem.IsMacOS() && request is DesktopBackend.Auto or DesktopBackend.MacOS)
        {
            return MacPlatform.Create();
        }

        if (!OperatingSystem.IsLinux())
        {
            // Edge case: no backend exists for this system yet; the application reports it when run.
            return new Result<IPlatform, PlatformException>(new PlatformException("No SoloUI backend is available for this system."));
        }

        var backend = ResolveLinuxBackend(request, Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"), Environment.GetEnvironmentVariable("DISPLAY"));

        if (backend is not (DesktopBackend.Wayland or DesktopBackend.X11))
        {
            return new Result<IPlatform, PlatformException>(new PlatformException($"The {backend} backend is unavailable."));
        }

        var (services, appearance) = LinuxServices.Create();
        if (backend == DesktopBackend.X11)
        {
            var x11 = X11Platform.Create(services, appearance);
            if (x11.IsSuccess) { return new(x11.Value); }
            (services as IDisposable)?.Dispose();
            return new(x11.Error);
        }

        var wayland = WaylandPlatform.Create(services, appearance, WaylandBackendOptions.None);
        if (wayland.IsSuccess) { return new(wayland.Value); }
        (services as IDisposable)?.Dispose();
        return new(wayland.Error);
    }

    internal static DesktopBackend ResolveLinuxBackend(DesktopBackend request, string? session, string? waylandDisplay, string? x11Display)
    {
        if (request != DesktopBackend.Auto) { return request; }
        // A display that is named counts for more than the kind of the session: a nested compositor such as gamescope offers
        // its programs only an X11 display and leaves the session type of the desktop around it as it was.
        if (!string.IsNullOrEmpty(waylandDisplay)) { return DesktopBackend.Wayland; }
        return !string.IsNullOrEmpty(x11Display) || session == "x11" ? DesktopBackend.X11 : DesktopBackend.Wayland;
    }
}
