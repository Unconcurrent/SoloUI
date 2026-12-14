using System.Globalization;
using System.Text;
using SoloUI.Platform;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private const int _noticeLimit = 32;
    private const int _noticeTextLimit = 16_384;
    private readonly Dictionary<string, NoticeDraft> _noticeDrafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActiveNotice> _activeNotices = new(StringComparer.Ordinal);
    private readonly Queue<(Window Window, ITerminalTransport? Transport, string Text, bool Reply)> _noticeQueue = new();
    private bool _writingNotices;
    private long _noticeSerial;

    private void ReportNotice(string text) => EnqueueNoticeWork(text, reply: false);

    private void EnqueueNoticeWork(string text, bool reply)
    {
        if (Window?.Host?.Application is not { } app || _noticeQueue.Count >= _noticeLimit) { return; }
        _noticeQueue.Enqueue((Window, _transport, text, reply));
        if (_writingNotices) { return; }
        _writingNotices = true;
        app.Dispatcher.Post(WriteNoticesAsync);
    }

    private async ValueTask WriteNoticesAsync()
    {
        try
        {
            while (_noticeQueue.TryDequeue(out var item))
            {
                if (!NoticeSourceLive(item.Window, item.Transport)) { continue; }
                if (item.Reply) { SendReply(item.Text); }
                else { await ApplyNoticeAsync(item.Window, item.Text); }
            }
        }
        finally { _writingNotices = false; }
    }

    private async ValueTask ApplyNoticeAsync(Window owner, string text)
    {
        if (owner.Host?.Application.Notifications is not { } service || service.Provider is not { } provider) { return; }
        var transport = _transport;
        int separator = text.IndexOf(';', StringComparison.Ordinal);
        if (separator < 0) { return; }
        var meta = ParseNoticeMetadata(text[..separator]);
        string id = meta.GetValueOrDefault("i", string.Empty);
        if (id.Length > 128 || !id.All(IsNoticeIdentifier)) { return; }
        string part = meta.GetValueOrDefault("p", "title");
        if (part == "?")
        {
            if (await DesktopNotifications.ReadFeaturesAsync(provider) is { } features && NoticeSourceLive(owner, transport))
            {
                SendNoticeCapabilities(id, features);
            }
            return;
        }
        if (part == "alive")
        {
            SendReply($"\u001b]99;i={NoticeReplyId(id)}:p=alive;{string.Join(',', _activeNotices.Keys.Where(IsNamedNotice))}\u001b\\");
            return;
        }
        if (part == "close")
        {
            _noticeDrafts.Remove(id);
            if (id.Length > 0 && _activeNotices.TryGetValue(id, out var shown)
                && (await shown.Notification.DismissAsync()).IsSuccess && _activeNotices.Remove(id))
            {
                if (shown.ReportClose && NoticeSourceLive(owner, transport)) { ReportNoticeClosure(id); }
            }
            return;
        }
        if (part is not ("title" or "body" or "buttons")) { return; }
        var draft = ReadNoticeDraft(id, part, text[(separator + 1)..], meta);
        if (draft is not null && await DesktopNotifications.ReadFeaturesAsync(provider) is { } capabilities
            && NoticeSourceLive(owner, transport))
        {
            await ShowNoticeAsync(service, provider, owner, id, draft, capabilities, transport);
        }
    }

    private void SendNoticeCapabilities(string id, NotificationFeatures features)
    {
        string action = features.HasFlag(NotificationFeatures.Activation) ? "a=report,focus:" : string.Empty;
        string close = features.HasFlag(NotificationFeatures.Close) ? "c=1:" : string.Empty;
        string body = features.HasFlag(NotificationFeatures.Body) ? ",body" : string.Empty;
        string buttons = features.HasFlag(NotificationFeatures.Actions) ? ",buttons" : string.Empty;
        string sound = features.HasFlag(NotificationFeatures.Sound) ? ":s=system,silent" : string.Empty;
        string expiry = features.HasFlag(NotificationFeatures.Expiry) ? ":w=1" : string.Empty;
        string urgency = features.HasFlag(NotificationFeatures.Urgency) ? ":u=0,1,2" : string.Empty;
        SendReply($"\u001b]99;i={id}:p=?;{action}{close}o=always,unfocused,invisible:" +
            $"p=title{body}{buttons}{sound}{expiry}{urgency}\u001b\\");
    }

    private NoticeDraft? ReadNoticeDraft(string id, string part, string value, Dictionary<string, string> meta)
    {
        if (!_noticeDrafts.TryGetValue(id, out var draft))
        {
            if (_noticeDrafts.Count >= _noticeLimit) { return null; }
            draft = new();
        }
        if (!draft.Append(part, value, meta.GetValueOrDefault("e") == "1"))
        {
            _noticeDrafts.Remove(id);
            return null;
        }
        foreach (var pair in meta)
        {
            if (pair.Key is "a" or "c" or "n" or "o" or "s" or "u" or "w") { draft.Meta[pair.Key] = pair.Value; }
        }
        if (meta.GetValueOrDefault("d") == "0")
        {
            _noticeDrafts[id] = draft;
            return null;
        }
        _noticeDrafts.Remove(id);
        return draft;
    }

    private async ValueTask ShowNoticeAsync(DesktopNotifications service, IDesktopNotifications provider, Window owner,
        string id, NoticeDraft draft,
        NotificationFeatures capabilities, ITerminalTransport? transport)
    {
        if (!ShouldShowNotice(draft.Meta.GetValueOrDefault("o"), owner) ||
            !draft.TryCreateNotice(capabilities, out var notice) || notice is null) { return; }

        string key = id.Length > 0 ? id : $"!{++_noticeSerial}";
        _activeNotices.TryGetValue(key, out var previous);
        if (previous is null && _activeNotices.Count >= _noticeLimit) { return; }
        var active = new ActiveNotice(transport, draft.ReportClose, draft.ReportAction, draft.FocusOnAction);
        void Receive(DesktopNotificationEvent ev) => NoticeCallback(owner, key, id, active, ev);

        DesktopNotification handle;
        if (previous is not null)
        {
            handle = previous.Notification;
            if (!(await handle.UpdateAsync(notice, Receive)).IsSuccess) { return; }
        }
        else
        {
            var issued = await service.ShowAsync(provider, notice, Receive);
            if (!issued.TryGetValue(out var accepted)) { return; }
            handle = accepted;
        }
        if (!NoticeSourceLive(owner, transport))
        {
            if (notice.Expiry <= 0) { _ = await handle.DismissAsync(); }
            handle.DetachReceiver();
            return;
        }
        active.Handle = handle;
        _activeNotices[key] = active;
        if (active.ReportClose && !capabilities.HasFlag(NotificationFeatures.Close)) { ReportNoticeClosure(id, "untracked"); }
    }

    private bool ShouldShowNotice(string? occasion, Window owner) => occasion switch
    {
        "unfocused" => owner.Host?.IsActive != true || !HasKeyboardFocus,
        "invisible" => owner.Host?.IsActive != true || !IsVisibleInTree,
        _ => true,
    };

    private bool NoticeSourceLive(Window owner, ITerminalTransport? transport) =>
        !_outputComplete && !IsDisposed && Window == owner && ReferenceEquals(_transport, transport);

    private void NoticeCallback(Window owner, string key, string id, ActiveNotice source, DesktopNotificationEvent ev)
    {
        if (!_activeNotices.TryGetValue(key, out var live) || !ReferenceEquals(live, source)) { return; }
        if (ev.Closed) { _activeNotices.Remove(key); }
        if (!NoticeSourceLive(owner, source.Transport)) { return; }
        if (ev.Closed)
        {
            if (source.ReportClose) { ReportNoticeClosure(id); }
            return;
        }

        if (source.FocusOnAction)
        {
            FocusNotificationSource();
            if (NoticeSourceLive(owner, source.Transport) && owner.Host is { IsRetiring: false, Surface: not null } host
                && !owner.IsActive)
            {
                host.Application.Dispatcher.Post(async () =>
                {
                    if (NoticeSourceLive(owner, source.Transport) && owner.Host == host && !host.IsRetiring)
                    {
                        _ = await ev.RequestActivationAsync(owner);
                    }
                });
            }
        }
        if (source.ReportAction)
        {
            string button = ev.Button == 0 ? string.Empty : ev.Button.ToString(CultureInfo.InvariantCulture);
            SendReply($"\u001b]99;i={NoticeReplyId(id)};{button}\u001b\\");
        }
    }

    internal virtual void FocusNotificationSource() => FocusTerminal();

    private void ReportNoticeClosure(string id, string reason = "") =>
        SendReply($"\u001b]99;i={NoticeReplyId(id)}:p=close;{reason}\u001b\\");

    private static string NoticeReplyId(string id) => id.Length == 0 ? "0" : id;
    private static bool IsNamedNotice(string id) => id[0] != '!';
    private static bool IsNoticeIdentifier(char ch) => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '+' or '.';

    private static Dictionary<string, string> ParseNoticeMetadata(string header)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string field in header.Split(':'))
        {
            int separator = field.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0) { result[field[..separator]] = field[(separator + 1)..]; }
        }
        return result;
    }

    private void RetireNotices()
    {
        foreach (var active in _activeNotices.Values) { active.Notification.DetachReceiver(); }
        _activeNotices.Clear();
        _noticeDrafts.Clear();
        _noticeQueue.Clear();
    }

    private sealed class ActiveNotice(ITerminalTransport? transport,
        bool reportClose, bool reportAction, bool focusOnAction)
    {
        internal ITerminalTransport? Transport { get; } = transport;
        internal bool ReportClose { get; } = reportClose;
        internal bool ReportAction { get; } = reportAction;
        internal bool FocusOnAction { get; } = focusOnAction;
        internal DesktopNotification? Handle { get; set; }
        internal DesktopNotification Notification => Handle ?? throw new InvalidOperationException("The notification is pending.");
    }

    private sealed class NoticeDraft
    {
        private readonly Dictionary<string, NoticeText> _parts = new(StringComparer.Ordinal);
        internal Dictionary<string, string> Meta { get; } = new(StringComparer.Ordinal);
        internal bool ReportClose => Meta.GetValueOrDefault("c") == "1";
        internal bool ReportAction => Meta.GetValueOrDefault("a")?.Split(',').Contains("report") == true;
        internal bool FocusOnAction => Meta.GetValueOrDefault("a")?.Split(',').Contains("-focus") != true;

        internal bool Append(string part, string value, bool encoded)
        {
            if (!_parts.TryGetValue(part, out var text)) { _parts[part] = text = new NoticeText(encoded); }
            return text.Append(value, encoded);
        }

        internal bool TryCreateNotice(NotificationFeatures features, out DesktopNotice? notice)
        {
            notice = null;
            if (!Read("title", out string title) || !Read("body", out string body) || !Read("buttons", out string buttons))
            {
                return false;
            }
            if (title.Length == 0) { (title, body) = (body, string.Empty); }
            if (title.Length == 0) { return false; }
            var labels = features.HasFlag(NotificationFeatures.Actions)
                ? buttons.Split('\u2028', StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray() : [];
            string? icon = DecodeNoticeMeta("n");
            if (icon is not null && !icon.All(IsNoticeIdentifier)) { icon = null; }
            string? sound = DecodeNoticeMeta("s");
            int expiry = int.TryParse(Meta.GetValueOrDefault("w"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int time)
                ? Math.Max(-1, time) : -1;
            byte? urgency = byte.TryParse(Meta.GetValueOrDefault("u"), CultureInfo.InvariantCulture, out var parsed) && parsed <= 2
                ? parsed : null;
            notice = new(0, title, features.HasFlag(NotificationFeatures.Body) ? body : string.Empty,
                features.HasFlag(NotificationFeatures.Icons) ? icon : null, labels,
                features.HasFlag(NotificationFeatures.Sound) ? sound : null, expiry, urgency,
                features.HasFlag(NotificationFeatures.Activation) && (ReportAction || FocusOnAction));
            return true;
        }

        private bool Read(string key, out string text)
        {
            if (_parts.TryGetValue(key, out var part)) { return part.Read(out text); }
            text = string.Empty;
            return true;
        }

        private string? DecodeNoticeMeta(string key)
        {
            var value = Meta.GetValueOrDefault(key);
            return TryStatusText(value, 256, out string? text) ? text : null;
        }
    }

    private sealed class NoticeText(bool encoded)
    {
        private readonly StringBuilder _complete = new();
        private readonly StringBuilder _chunk = new();
        private readonly List<byte>? _bytes = encoded ? [] : null;

        internal bool Append(string value, bool incomingEncoded)
        {
            int size = _complete.Length + (_bytes?.Count ?? 0) + _chunk.Length + value.Length;
            if (encoded != incomingEncoded || size > _noticeTextLimit) { return false; }
            if (!encoded) { _complete.Append(value); return true; }
            _chunk.Append(value);
            // Padded chunks are complete Base64 units. Unpadded pieces may be one combined stream.
            if (value.EndsWith('=')) { return DecodeChunk(); }
            return true;
        }

        internal bool Read(out string text)
        {
            if (!DecodeChunk()) { text = string.Empty; return false; }
            try { text = _bytes is null ? _complete.ToString() : _statusUtf8.GetString(_bytes.ToArray()); }
            catch (DecoderFallbackException) { text = string.Empty; return false; }
            return !text.Any(char.IsControl);
        }

        private bool DecodeChunk()
        {
            if (_chunk.Length == 0) { return true; }
            if (_bytes is not { } bytes) { return false; }
            try
            {
                string base64 = _chunk.ToString();
                bytes.AddRange(Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '=')));
                _chunk.Clear();
                return true;
            }
            catch (FormatException) { return false; }
        }
    }
}
