using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacDesktopNotifications(MacPlatform platform) : IDesktopNotifications, IDisposable
{
    private const string _framework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";
    private static nint _module;
    private static nint _delegateClass;
    private static readonly ConcurrentDictionary<nint, MacDesktopNotifications> _delegates = new();

    private readonly MacPlatform _platform = platform;
    private readonly string _prefix = $"soloui-{Environment.ProcessId}-{Guid.NewGuid():N}-";
    private readonly ConcurrentDictionary<uint, Receipt> _receivers = new();
    private readonly Dictionary<uint, nint> _categories = [];
    private nint _center;
    private nint _delegate;
    private Task<bool>? _authorizing;
    private uint _next;
    private bool _disposed;

    public async ValueTask<NotificationFeatures?> ReadFeaturesAsync()
    {
        if (!EnsureCenter()) { return null; }
        bool permitted = await MacNotificationBlocks.ReadPermission(_center);
        return permitted && !_disposed ? NotificationFeatures.Body | NotificationFeatures.Activation | NotificationFeatures.Actions
            | NotificationFeatures.Close | NotificationFeatures.Sound : null;
    }

    public async ValueTask<uint?> ShowAsync(DesktopNotice notice, Action<NoticeEvent> receive)
    {
        if (!EnsureCenter() || _next == uint.MaxValue || notice.Buttons.Count > 8) { return null; }
        var permission = _authorizing ??= MacNotificationBlocks.Authorize(_center).AsTask();
        bool allowed = await permission;
        if (ReferenceEquals(_authorizing, permission)) { _authorizing = null; }
        if (!allowed || _disposed || (notice.Replace != 0 && !_receivers.ContainsKey(notice.Replace))) { return null; }
        uint id = ++_next;
        var pending = CreateRequest(id, notice, receive);
        if (pending is null) { return null; }
        bool accepted = await pending;
        if (!accepted || _disposed)
        {
            _receivers.TryRemove(id, out _);
            RemoveCategory(id);
            return null;
        }
        Remove(notice.Replace);
        return id;
    }

    public ValueTask<bool> CloseAsync(uint id) => new(Remove(id));

    public void Forget(uint id)
    {
        if (_receivers.TryGetValue(id, out var receipt)) { receipt.Forget(); }
    }

    private bool EnsureCenter()
    {
        if (_disposed) { return false; }
        if (_center != 0) { return true; }
        using var pool = new MacAutoreleasePool();
        if (Get(Get(Class("NSBundle"), Selector("mainBundle")), Selector("bundleIdentifier")) == 0
            || !MacNotificationBlocks.IsAvailable || (_module == 0 && !NativeLibrary.TryLoad(_framework, out _module))
            || !EnsureDelegateClass())
        {
            return false;
        }
        _center = Get(Get(Class("UNUserNotificationCenter"), Selector("currentNotificationCenter")), Selector("retain"));
        if (_center == 0) { return false; }
        _delegate = Get(Get(_delegateClass, Selector("alloc")), Selector("init"));
        if (_delegate == 0)
        {
            Send(_center, Selector("release"));
            _center = 0;
            return false;
        }
        _delegates.TryAdd(_delegate, this);
        Send(_center, Selector("setDelegate:"), _delegate);
        return true;
    }

    private Task<bool>? CreateRequest(uint id, DesktopNotice notice, Action<NoticeEvent> receive)
    {
        using var pool = new MacAutoreleasePool();
        using var key = new MacString(Id(id));
        nint category = CreateCategory(key.Handle, notice.Buttons);
        if (category == 0) { return null; }
        nint content = Get(Get(Class("UNMutableNotificationContent"), Selector("alloc")), Selector("init"));
        if (content == 0) { return null; }
        try
        {
            using var title = new MacString(notice.Title);
            using var body = new MacString(notice.Body);
            Send(content, Selector("setTitle:"), title.Handle);
            Send(content, Selector("setBody:"), body.Handle);
            Send(content, Selector("setCategoryIdentifier:"), key.Handle);
            if (notice.Sound != "silent")
            {
                Send(content, Selector("setSound:"), Get(Class("UNNotificationSound"), Selector("defaultSound")));
            }
            nint request = Get(Class("UNNotificationRequest"), Selector("requestWithIdentifier:content:trigger:"), key.Handle, content, 0);
            if (request == 0) { return null; }
            _categories.Add(id, Get(category, Selector("retain")));
            _receivers.TryAdd(id, new Receipt(receive, notice.Activate, notice.Buttons.Count));
            PublishCategories();
            return MacNotificationBlocks.Submit(_center, request).AsTask();
        }
        finally { Send(content, Selector("release")); }
    }

    private static nint CreateCategory(nint id, IReadOnlyList<string> buttons)
    {
        nint items = Get(Class("NSMutableArray"), Selector("array"));
        for (int index = 0; index < buttons.Count; index++)
        {
            using var actionId = new MacString((index + 1).ToString(CultureInfo.InvariantCulture));
            using var label = new MacString(buttons[index]);
            nint action = Get(Class("UNNotificationAction"), Selector("actionWithIdentifier:title:options:"),
                actionId.Handle, label.Handle, 0);
            if (action == 0) { return 0; }
            Send(items, Selector("addObject:"), action);
        }
        nint empty = Get(Class("NSArray"), Selector("array"));
        return CreateCategory(Class("UNNotificationCategory"), Selector("categoryWithIdentifier:actions:intentIdentifiers:options:"),
            id, items, empty, 1);
    }

    private void PublishCategories()
    {
        foreach (uint id in _categories.Keys.ToArray())
        {
            if (!_receivers.ContainsKey(id)) { RemoveCategory(id); }
        }
        nint set = Get(Class("NSMutableSet"), Selector("set"));
        foreach (nint category in _categories.Values) { Send(set, Selector("addObject:"), category); }
        Send(_center, Selector("setNotificationCategories:"), set);
    }

    private void RemoveCategory(uint id)
    {
        if (_categories.Remove(id, out nint category)) { Send(category, Selector("release")); }
    }

    private bool Remove(uint id)
    {
        if (_center == 0 || !_receivers.TryRemove(id, out _)) { return false; }
        using var pool = new MacAutoreleasePool();
        using var key = new MacString(Id(id));
        nint ids = Get(Class("NSArray"), Selector("arrayWithObject:"), key.Handle);
        Send(_center, Selector("removePendingNotificationRequestsWithIdentifiers:"), ids);
        Send(_center, Selector("removeDeliveredNotificationsWithIdentifiers:"), ids);
        RemoveCategory(id);
        PublishCategories();
        return true;
    }

    private void HandleResponse(nint response)
    {
        nint notification = Get(response, Selector("notification"));
        nint request = Get(notification, Selector("request"));
        nint id = Get(request, Selector("identifier"));
        nint activator = Get(response, Selector("actionIdentifier"));
        if (id == 0 || activator == 0) { return; }
        var identifier = MacServices.ReadString(id);
        if (!identifier.StartsWith(_prefix, StringComparison.Ordinal)
            || !uint.TryParse(identifier.AsSpan(_prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out uint handle)
            || !_receivers.TryRemove(handle, out var receipt))
        {
            return;
        }
        var action = MacServices.ReadString(activator);
        if (IsDefaultAction(activator) && receipt.Activate)
        {
            receipt.Receive?.Invoke(new NoticeEvent(false, 0));
        }
        else if (int.TryParse(action, NumberStyles.None, CultureInfo.InvariantCulture, out int button)
            && button > 0 && button <= receipt.Buttons)
        {
            receipt.Receive?.Invoke(new NoticeEvent(false, button));
        }
        receipt.Receive?.Invoke(new NoticeEvent(true, 0));
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_center == 0) { return; }
        using var pool = new MacAutoreleasePool();
        _delegates.TryRemove(_delegate, out _);
        Send(_center, Selector("setDelegate:"), (nint)0);
        foreach (uint id in _receivers.Keys) { Remove(id); }
        foreach (uint id in _categories.Keys.ToArray()) { RemoveCategory(id); }
        Send(_delegate, Selector("release"));
        Send(_center, Selector("release"));
        _delegate = _center = 0;
    }

    private static bool IsDefaultAction(nint identifier) =>
        NativeLibrary.TryGetExport(_module, "UNNotificationDefaultActionIdentifier", out nint exported)
        && Boolean(identifier, Selector("isEqualToString:"), Marshal.ReadIntPtr(exported)) != 0;

    private string Id(uint id) => _prefix + id.ToString(CultureInfo.InvariantCulture);

    private static unsafe bool EnsureDelegateClass()
    {
        if (_delegateClass != 0) { return true; }
        nint type = AllocateClass(Class("NSObject"), "SoloUINotificationDelegate", 0);
        if (type == 0) { return false; }
        nint protocol = Protocol("UNUserNotificationCenterDelegate");
        if (protocol != 0) { _ = AddProtocol(type, protocol); }
        if (AddMethod(type, Selector("userNotificationCenter:willPresentNotification:withCompletionHandler:"),
                (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&Present, "v@:@@@?") == 0
            || AddMethod(type, Selector("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:"),
                (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&Respond, "v@:@@@?") == 0)
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        _delegateClass = type;
        return true;
    }

    [UnmanagedCallersOnly]
    private static unsafe void Present(nint self, nint selector, nint center, nint notification, nint completion)
    {
        if (completion != 0)
        {
            ((delegate* unmanaged<nint, nuint, void>)((Block*)completion)->Invoke)(completion, 16 | 8 | 2);
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "Native callback exception boundary.")]
    [UnmanagedCallersOnly]
    private static unsafe void Respond(nint self, nint selector, nint center, nint response, nint completion)
    {
        if (_delegates.TryGetValue(self, out var owner))
        {
            try { owner.HandleResponse(response); }
            catch (Exception exception) { owner._platform.PostNotificationFailure(exception); }
        }
        if (completion != 0) { ((delegate* unmanaged<nint, void>)((Block*)completion)->Invoke)(completion); }
    }

    private sealed class Receipt(Action<NoticeEvent> receive, bool activate, int buttons)
    {
        private Action<NoticeEvent>? _receive = receive;
        internal Action<NoticeEvent>? Receive => Volatile.Read(ref _receive);
        internal bool Activate { get; } = activate;
        internal int Buttons { get; } = buttons;
        internal void Forget() => Volatile.Write(ref _receive, null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Block
    {
        internal nint Class;
        internal int Flags, Reserved;
        internal nint Invoke;
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint CreateCategory(nint receiver, nint selector, nint id, nint actions, nint intents, nuint options);
}
