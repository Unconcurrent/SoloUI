using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private async ValueTask<string> NotifyAsync(string arguments)
    {
        if (_application is null) return NotificationFailure("There is no desktop in this command host.");
        using var document = JsonDocument.Parse(arguments);
        var request = document.RootElement;
        var title = request.GetProperty("title").GetString();
        if (string.IsNullOrWhiteSpace(title)) return NotificationFailure("A notification needs a title.");
        var body = request.TryGetProperty("body", out var text) ? text.GetString() : null;
        var options = new DesktopNotificationOptions(title) { Body = body ?? string.Empty };
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { _application.Dispatcher.Post(Show); }
        catch (InvalidOperationException) { return NotificationFailure("The desktop session is no longer available."); }
        return await completion.Task.WaitAsync(_lifetime).ConfigureAwait(false);

        async ValueTask Show()
        {
            if (!IsLive) { completion.TrySetCanceled(_lifetime); return; }
            try
            {
                var result = await _application.Notifications.ShowAsync(options);
                completion.TrySetResult(result.IsSuccess ? "{\"ok\":true}" : NotificationFailure(result.Error.Message));
            }
            catch (Exception error) when (IsLoadError(error)) { completion.TrySetResult(NotificationFailure(error.Message)); }
        }
    }

    private static string NotificationFailure(string message) =>
        $"{{\"ok\":false,\"code\":\"unavailable\",\"message\":\"{JsonEncodedText.Encode(message)}\"}}";
}
