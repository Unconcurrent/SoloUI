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
