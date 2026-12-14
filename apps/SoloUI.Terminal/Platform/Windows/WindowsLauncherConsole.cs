using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.Windows;

[SupportedOSPlatform("windows")]
internal static partial class WindowsLauncherConsole
{
    internal static bool HasReleaseOffer
    {
        get
        {
            using var offer = OpenReleaseOffer();
            return !offer.IsInvalid;
        }
    }

    internal static EventWaitHandle? RegisterDelegatedConsole(SafeWaitHandle client)
    {
        uint process = GetProcessId(client);
        if (process == 0) { return null; }
        string name = @"Local\SoloTerm.Launch.DelegatedConsole." + process.ToString(CultureInfo.InvariantCulture);
        try { return new EventWaitHandle(false, EventResetMode.ManualReset, name); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static void ReleaseOwnedConsole()
    {
        // Only our delegated presentation owner can offer release. CLI paths never accept it.
        using var offer = OpenReleaseOffer();
        if (!offer.IsInvalid && FreeConsole() != 0) { _ = SetEvent(offer); }
    }

    private static SafeWaitHandle OpenReleaseOffer() => OpenEvent(2, 0,
        @"Local\SoloTerm.Launch.GraphicalConsole." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

    [LibraryImport("kernel32.dll", EntryPoint = "OpenEventW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeWaitHandle OpenEvent(uint access, int inherit, string name);

    [LibraryImport("kernel32.dll")]
    private static partial int FreeConsole();

    [LibraryImport("kernel32.dll")]
    private static partial int SetEvent(SafeWaitHandle handle);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetProcessId(SafeWaitHandle process);
}
