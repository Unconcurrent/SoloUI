using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsStatusItems : IDesktopNotifications
{
    private readonly Dictionary<uint, Notice> _notices = [];

    ValueTask<NotificationFeatures?> IDesktopNotifications.ReadFeaturesAsync() =>
        new(EnsureWindow() && FindWindow("Shell_TrayWnd", null) != 0
            ? NotificationFeatures.Body | NotificationFeatures.Activation | NotificationFeatures.Close
                | NotificationFeatures.Sound | NotificationFeatures.Urgency
            : null);

    ValueTask<uint?> IDesktopNotifications.ShowAsync(DesktopNotice notice, Action<NoticeEvent> receive)
    {
        if (!EnsureWindow() || _nextId == ushort.MaxValue || notice.Buttons.Count != 0
            || (notice.Replace != 0 && !_notices.ContainsKey(notice.Replace)))
        {
            return new((uint?)null);
        }
        uint id = ++_nextId;
        var data = NoticeData(id);
        data.Flags = 0x0017; // message, window icon, tip, and balloon
        data.Icon = LoadIcon(0, 32512);
        CopyText(notice.ApplicationName, new Span<char>(data.Tip, 128));
        CopyText(notice.Title, new Span<char>(data.InfoTitle, 64));
        CopyText(notice.Body.Length == 0 ? notice.Title : notice.Body, new Span<char>(data.Info, 256));
        data.InfoFlags = notice.Urgency == 2 ? 2u : 1u;
        if (notice.Sound == "silent") { data.InfoFlags |= 0x10; }
        if (NotifyIcon(0, ref data) == 0) { return new((uint?)null); }
        data.Version = 4;
        if (NotifyIcon(4, ref data) == 0)
        {
            _ = NotifyIcon(2, ref data);
            return new((uint?)null);
        }

        _notices.Add(id, new(receive, notice.Activate));
        RemoveNotice(notice.Replace);
        return new(id);
    }

    ValueTask<bool> IDesktopNotifications.CloseAsync(uint id) => new(RemoveNotice(id, requireNative: true));

    void IDesktopNotifications.Forget(uint id)
    {
        // Keep a shell notification already presented until the desktop retires its native entry.
        if (_notices.TryGetValue(id, out var notice)) { notice.Receive = null; }
    }

    private bool RemoveNotice(uint id, bool requireNative = false)
    {
        if (!_notices.ContainsKey(id)) { return false; }
        var data = NoticeData(id);
        if (NotifyIcon(2, ref data) == 0 && requireNative) { return false; }
        _notices.Remove(id);
        return true;
    }

    private NotifyData NoticeData(uint id) => new()
    {
        Size = (uint)sizeof(NotifyData),
        Window = _window,
        Id = id,
        Callback = CallbackMessage,
    };

    private void DispatchNotice(uint id, uint message)
    {
        if (message is not (0x403 or 0x404 or 0x405) || !_notices.TryGetValue(id, out var notice)) { return; }
        RemoveNotice(id);
        if (message == 0x405 && notice.Activate) { notice.Receive?.Invoke(new NoticeEvent(false, 0)); }
        notice.Receive?.Invoke(new NoticeEvent(true, 0));
    }

    private void EndNotices(bool notify)
    {
        foreach (var (id, notice) in _notices)
        {
            var data = NoticeData(id);
            _ = NotifyIcon(2, ref data);
            if (notify) { notice.Receive?.Invoke(new NoticeEvent(true, 0)); }
        }
        _notices.Clear();
    }

    private static void CopyText(string source, Span<char> target)
    {
        int length = Math.Min(source.Length, target.Length - 1);
        if (length > 0 && char.IsHighSurrogate(source[length - 1])) { length--; }
        source.AsSpan(0, length).CopyTo(target);
        target[length] = '\0';
    }

    private sealed class Notice(Action<NoticeEvent> receive, bool activate)
    {
        internal Action<NoticeEvent>? Receive { get; set; } = receive;
        internal bool Activate { get; } = activate;
    }

    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")]
    private static partial nint LoadIcon(nint instance, nint name);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string className, string? title);
}
