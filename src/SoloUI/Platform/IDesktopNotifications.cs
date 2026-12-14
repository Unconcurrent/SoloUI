namespace SoloUI.Platform;

internal sealed record DesktopNotice(uint Replace, string Title, string Body, string? Icon, IReadOnlyList<string> Buttons,
    string? Sound, int Expiry, byte? Urgency, bool Activate)
{
    internal string ApplicationName { get; init; } = "Sologub's Terminal";
}

internal readonly record struct NoticeEvent(bool Closed, int Button, string? ActivationToken = null);

internal interface IDesktopNotifications
{
    ValueTask<NotificationFeatures?> ReadFeaturesAsync();
    ValueTask<uint?> ShowAsync(DesktopNotice notice, Action<NoticeEvent> receive);
    ValueTask<bool> CloseAsync(uint id);
    void Forget(uint id);
}
