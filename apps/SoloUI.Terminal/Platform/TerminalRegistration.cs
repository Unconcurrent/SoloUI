using SoloUI.Terminal.Platform.Windows;
using SoloUI.Terminal.Platform.Unix;

namespace SoloUI.Terminal.Platform;

internal abstract class TerminalRegistration
{
    internal static TerminalRegistration? ForDesktop()
    {
        if (OperatingSystem.IsWindows()) { return new WindowsTerminalRegistration(); }
        if (OperatingSystem.IsLinux()) { return LinuxTerminalRegistration.Create(); }
        return null;
    }

    internal abstract ValueTask<RegistrationState> ReadAsync();
    internal abstract ValueTask<RegistrationState> RegisterAsync();
    internal abstract ValueTask<RegistrationState> RemoveAsync();
    internal abstract ValueTask<string> OpenChooserAsync();
    internal virtual string ChooseText => "Open default terminal settings";
}

internal enum RegistrationState { Unavailable, Unregistered, Registered, Selected, ChooseAnother }
