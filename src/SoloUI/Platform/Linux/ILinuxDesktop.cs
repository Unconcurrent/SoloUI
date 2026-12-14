namespace SoloUI.Platform.Linux;

// Services own the bus while the backend controls polling and its native desktop lifetime.
internal interface ILinuxDesktop
{
    TimeProvider Time { get; }
    LinuxWake Wake { get; }
    ILinuxBusPoll? Bus { get; set; }
    LinuxDesktopPreferences Preferences { get; }
    bool HasClipboard { get; }
    IMimeClipboard? MimeClipboard => null;
    bool HasInputMethods { get; }

    void UpdatePreferences(in LinuxDesktopPreferences preferences);
    ValueTask<Result<string, ClipboardUnavailableException>> ReadClipboard(CancellationToken cancellationToken);
    ValueTask<Result<string, ClipboardUnavailableException>> ReadClipboardAfterDialog(
        IPlatformSurface owner, CancellationToken cancellationToken) => ReadClipboard(cancellationToken);
    Result<ClipboardUnavailableException> SetClipboardText(string text);
}
