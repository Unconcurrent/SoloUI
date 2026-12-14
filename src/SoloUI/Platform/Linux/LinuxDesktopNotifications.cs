using System.Globalization;
using System.Net;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxDesktopNotifications(DbusClient bus) : IDesktopNotifications
{
    private const string _contract = "org.freedesktop.Notifications";
    private const string _path = "/org/freedesktop/Notifications";
    private readonly Dictionary<uint, ActiveNotification> _receivers = [];
    private uint _nextHandle;
    private string? _sender;
    private string? _observedOwner;
    private bool _ownerObserved;
    private bool _bodyMarkup;
    private bool _watchingOwners;
    private bool _ended;
    private Task<bool>? _subscribed;

    public async ValueTask<NotificationFeatures?> ReadFeaturesAsync()
    {
        if (_ended || !await EnsureSubscribedAsync()) { return null; }
        NotificationFeatures? features = null;
        using var reply = await CallAsync("GetCapabilities\0"u8, readReply: message => features = ReadFeatures(message));
        return _sender is not null && _sender == reply?.Sender ? features : null;
    }

    private NotificationFeatures? ReadFeatures(DbusMessage reply)
    {
        if (_ended || reply.Sender is not { Length: > 0 } sender || (_ownerObserved && _observedOwner != sender)) { return null; }
        if (_sender != sender)
        {
            RetireSender();
            _sender = sender;
        }

        _bodyMarkup = false;
        var features = NotificationFeatures.Expiry | NotificationFeatures.Icons | NotificationFeatures.Urgency | NotificationFeatures.Close;
        var root = reply.Read();
        if (root.TryContainer(out var capabilities))
        {
            while (capabilities.TryString(out string name))
            {
                if (name == "body-markup") { _bodyMarkup = true; }
                features |= name switch
                {
                    "body" => NotificationFeatures.Body,
                    "actions" => NotificationFeatures.Activation | NotificationFeatures.Actions,
                    "sound" => NotificationFeatures.Sound,
                    _ => NotificationFeatures.None,
                };
            }
        }
        return features;
    }

    public async ValueTask<uint?> ShowAsync(DesktopNotice notice, Action<NoticeEvent> receive)
    {
        var sender = _sender;
        if (sender is null) { return null; }
        uint nativeReplacement = 0;
        if (notice.Replace != 0)
        {
            if (!_receivers.TryGetValue(notice.Replace, out var previous)) { return null; }
            nativeReplacement = previous.NativeId;
        }
        var request = notice with { Replace = nativeReplacement };
        uint? handle = null;
        using var result = await CallAsync("Notify\0"u8, (ref DbusWriter writer) => WriteNotice(ref writer, request, _bodyMarkup),
            sender, reply => handle = AcceptNotice(reply, sender, notice.Replace, receive));
        // A close delivered after the reply has already been queued against this generation.
        return handle;
    }

    private uint? AcceptNotice(DbusMessage reply, string sender, uint replace, Action<NoticeEvent> receive)
    {
        if (_sender != sender || reply.Sender != sender) { return null; }
        var reader = reply.Read();
        if (!reader.TryUInt32(out uint id) || id == 0) { return null; }
        _receivers.Remove(replace);
        uint handle = ++_nextHandle;
        _receivers[handle] = new(id, receive);
        return handle;
    }

    public async ValueTask<bool> CloseAsync(uint id)
    {
        if (_sender is not { } sender || !_receivers.TryGetValue(id, out var notice)) { return false; }
        using var reply = await CallAsync("CloseNotification\0"u8, (ref DbusWriter writer) => writer.UInt32(notice.NativeId),
            sender, message =>
            {
                if (message.Sender == sender && _sender == sender) { _receivers.Remove(id); }
            });
        return reply?.Sender == sender;
    }

    public void Forget(uint id) => _receivers.Remove(id);

    internal void End()
    {
        _ended = true;
        RetireSender();
    }

    private void RetireSender()
    {
        _sender = null;
        _bodyMarkup = false;
        var retired = _receivers.Values.ToArray();
        _receivers.Clear();
        foreach (var notice in retired) { notice.Receive(new NoticeEvent(true, 0)); }
    }

    private bool ReadOwnerChange(DbusMessage message)
    {
        if (message.Sender != "org.freedesktop.DBus" || message.Path != "/org/freedesktop/DBus"
            || !message.IsSignal("org.freedesktop.DBus\0"u8, "NameOwnerChanged\0"u8)) { return false; }
        var reader = message.Read();
        if (!reader.TryString(out string name) || name != _contract ||
            !reader.TryString(out _) || !reader.TryString(out string owner)) { return false; }

        _ownerObserved = true;
        _observedOwner = owner.Length == 0 ? null : owner;
        if (_sender != _observedOwner) { RetireSender(); }
        return true;
    }

    internal void Signal(DbusMessage message)
    {
        if (_ended || ReadOwnerChange(message) || _sender is null || message.Sender != _sender || message.Path != _path) { return; }
        var reader = message.Read();
        if (!reader.TryUInt32(out uint id)) { return; }
        foreach (var (handle, notice) in _receivers)
        {
            if (notice.NativeId != id) { continue; }
            if (message.IsSignal("org.freedesktop.Notifications\0"u8, "NotificationClosed\0"u8))
            {
                _receivers.Remove(handle);
                notice.Receive(new NoticeEvent(true, 0));
            }
            else if (message.IsSignal("org.freedesktop.Notifications\0"u8, "ActivationToken\0"u8) && reader.TryString(out var token))
            {
                notice.ActivationToken = token;
            }
            else if (message.IsSignal("org.freedesktop.Notifications\0"u8, "ActionInvoked\0"u8) && reader.TryString(out var action))
            {
                var tokenToUse = notice.ActivationToken;
                notice.ActivationToken = null;
                if (action == "default") { notice.Receive(new NoticeEvent(false, 0, tokenToUse)); }
                else if (int.TryParse(action, NumberStyles.None, CultureInfo.InvariantCulture, out int button) && button > 0)
                {
                    notice.Receive(new NoticeEvent(false, button, tokenToUse));
                }
            }
            return;
        }
    }

    private async ValueTask<bool> EnsureSubscribedAsync()
    {
        if (await (_subscribed ??= SubscribeAsync())) { return !_ended; }
        _subscribed = null;
        return false;
    }

    private async Task<bool> SubscribeAsync()
    {
        if (!_watchingOwners)
        {
            _watchingOwners = await AddMatchAsync(
                "type='signal',sender='org.freedesktop.DBus',path='/org/freedesktop/DBus'," +
                "interface='org.freedesktop.DBus',member='NameOwnerChanged',arg0='" + _contract + "'");
            if (!_watchingOwners || _ended) { return false; }
        }

        return await AddMatchAsync("type='signal',sender='" + _contract + "',interface='" + _contract + "'");
    }

    private async ValueTask<bool> AddMatchAsync(string rule)
    {
        using var reply = await QueueAsync(DbusMessage.CreateCall("org.freedesktop.DBus\0"u8, "/org/freedesktop/DBus\0"u8,
            "org.freedesktop.DBus\0"u8, "AddMatch\0"u8), (ref DbusWriter writer) => writer.String(rule));
        return reply is not null;
    }

    private ValueTask<DbusMessage?> CallAsync(ReadOnlySpan<byte> operation, WriteArguments? write = null, string? sender = null,
        Action<DbusMessage>? readReply = null)
    {
        ReadOnlySpan<byte> destination = sender is null ? "org.freedesktop.Notifications\0"u8
            : System.Text.Encoding.UTF8.GetBytes(sender + '\0');
        return QueueAsync(DbusMessage.CreateCall(destination, "/org/freedesktop/Notifications\0"u8,
            "org.freedesktop.Notifications\0"u8, operation), write, readReply);
    }

    private async ValueTask<DbusMessage?> QueueAsync(Result<DbusMessage, PlatformException> created, WriteArguments? write,
        Action<DbusMessage>? readReply = null)
    {
        if (!created.IsSuccess) { return null; }
        using var request = created.Value;
        if (_ended) { return null; }
        var writer = request.Append();
        if (write is not null && !write(ref writer)) { return null; }
        var queued = bus.Queue(request, TimeSpan.FromSeconds(5), readReply);
        if (!queued.IsSuccess) { return null; }
        var result = await queued.Value.Completion;
        return result.IsSuccess ? result.Value : null;
    }

    private static bool WriteNotice(ref DbusWriter writer, DesktopNotice notice, bool bodyMarkup) =>
        writer.String(notice.ApplicationName) && writer.UInt32(notice.Replace) && writer.String(notice.Icon ?? string.Empty) &&
        writer.String(notice.Title) && writer.String(bodyMarkup ? WebUtility.HtmlEncode(notice.Body) : notice.Body) &&
        WriteActions(ref writer, notice) && WriteHints(ref writer, notice) && writer.Int32(notice.Expiry);

    private static bool WriteActions(ref DbusWriter writer, DesktopNotice notice)
    {
        if (!writer.Open('a', "s\0"u8, out var items)) { return false; }
        bool complete = false;
        try
        {
            if (notice.Activate && !(items.String("default") && items.String("Open"))) { return false; }
            for (int i = 0; i < notice.Buttons.Count; i++)
            {
                if (!items.String((i + 1).ToString(CultureInfo.InvariantCulture)) || !items.String(notice.Buttons[i])) { return false; }
            }
            complete = writer.Close(ref items);
            return complete;
        }
        finally
        {
            if (!complete && items.IsOpen) { writer.Abandon(ref items); }
        }
    }

    private static bool WriteHints(ref DbusWriter writer, DesktopNotice notice)
    {
        if (!writer.Open('a', "{sv}\0"u8, out var hints)) { return false; }
        try
        {
            if (notice.Urgency is { } urgency && !WriteHint(ref hints, "urgency", "y\0"u8,
                (ref DbusWriter variant) => variant.Byte(urgency))) { return false; }

            if (notice.Sound == "silent" && !WriteHint(ref hints, "suppress-sound", "b\0"u8,
                static (ref DbusWriter variant) => variant.Boolean(true))) { return false; }

            return writer.Close(ref hints);
        }
        finally
        {
            if (hints.IsOpen) { writer.Abandon(ref hints); }
        }
    }

    private static bool WriteHint(ref DbusWriter writer, string name, ReadOnlySpan<byte> type, WriteArguments fill)
    {
        if (!writer.Open('e', [], out var item)) { return false; }
        try
        {
            if (!item.String(name) || !item.Open('v', type, out var variant)) { return false; }
            try
            {
                if (!fill(ref variant) || !item.Close(ref variant)) { return false; }
            }
            finally
            {
                if (variant.IsOpen) { item.Abandon(ref variant); }
            }
            return writer.Close(ref item);
        }
        finally
        {
            if (item.IsOpen) { writer.Abandon(ref item); }
        }
    }

    private sealed record ActiveNotification(uint NativeId, Action<NoticeEvent> Receive)
    {
        internal string? ActivationToken { get; set; }
    }

    private delegate bool WriteArguments(ref DbusWriter writer);
}
