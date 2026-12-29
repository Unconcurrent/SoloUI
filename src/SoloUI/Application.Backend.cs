namespace SoloUI;

/// <summary>The desktop backend requested when the application starts.</summary>
public enum DesktopBackend
{
    /// <summary>Selects the backend for the host session.</summary>
    Auto,
    /// <summary>Requests native Wayland.</summary>
    Wayland,
    /// <summary>Requests X11.</summary>
    X11,
    /// <summary>Requests the Windows desktop backend.</summary>
    Windows,
    /// <summary>Requests the macOS desktop backend.</summary>
    MacOS,
}

public sealed partial class Application
{
    /// <summary>Configures the macOS application menu before the application starts.</summary>
    /// <param name="name">The application name shown in About, Hide and Quit menu items.</param>
    /// <param name="version">The version shown by the About panel.</param>
    /// <param name="copyright">Optional copyright text shown by the About panel.</param>
    /// <param name="credits">Credits text shown by the About panel.</param>
    /// <param name="checkForUpdates">Optional action shown as Check for updates in the application menu. Invoked on the UI thread.</param>
    /// <param name="showAbout">Action on the UI thread, or null for the standard About panel.</param>
    /// <remarks>This configures the native application menu on macOS and has no effect on other platforms.</remarks>
    /// <exception cref="InvalidOperationException">
    /// The application has started, the menu was already configured, or the call is from another thread.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The application has been disposed.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> or <paramref name="version"/> is empty.</exception>
    public void ConfigureMacApplicationMenu(string name, string version, string? copyright = null, string credits = "",
        Action? checkForUpdates = null, Action? showAbout = null)
    {
        VerifyConfigurationAccess();
        if (_started) { throw new InvalidOperationException("Configure the macOS application menu before Run."); }
        if (_applicationMenu is not null) { throw new InvalidOperationException("The macOS application menu is already configured."); }
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(credits);
        QuitOnMacCommandQ = true;
        _applicationMenu = (name, version, copyright, credits, checkForUpdates, showAbout);
    }

    /// <summary>Gets or sets the backend request. Set it before starting the application.</summary>
    public DesktopBackend Backend
    {
        get => field;
        set
        {
            ThrowIfNotOwningThread();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                throw new InvalidOperationException("Configure the desktop backend before Run.");
            }

            if (value is < DesktopBackend.Auto or > DesktopBackend.MacOS)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            field = value;
        }
    }
}
