using SoloUI.Platform;

namespace SoloUI;

/// <summary>Optional features offered by the current notification service.</summary>
[Flags]
public enum NotificationFeatures
{
    /// <summary>No optional features.</summary>
    None = 0,
    /// <summary>Supports body text.</summary>
    Body = 1,
    /// <summary>Reports default activation.</summary>
    Activation = 2,
    /// <summary>Reports desktop dismissal.</summary>
    Close = 4,
    /// <summary>Accepts a requested expiry.</summary>
    Expiry = 8,
    /// <summary>Supports icon names.</summary>
    Icons = 32,
    /// <summary>Accepts a requested sound policy.</summary>
    Sound = 16,
    /// <summary>Accepts an urgency hint.</summary>
    Urgency = 64,
    /// <summary>Supports numbered action buttons.</summary>
    Actions = 128,
}

/// <summary>Content of a desktop notification.</summary>
public sealed class DesktopNotificationOptions
{
    /// <summary>Creates a notification with the title shown by the desktop.</summary>
    public DesktopNotificationOptions(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = title;
    }

    /// <summary>Gets the title.</summary>
    public string Title { get; }

    /// <summary>Gets the supplemental text.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Gets the optional application name displayed by the desktop.</summary>
    public string? ApplicationName { get; init; }

    /// <summary>Gets the optional desktop icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>Gets the action labels, numbered in display order starting at one.</summary>
    public IReadOnlyList<string> Buttons { get; init; } = [];

    /// <summary>Gets the requested sound policy, such as silent, or null for the desktop default.</summary>
    public string? Sound { get; init; }

    /// <summary>Gets the requested lifetime in milliseconds. Minus one requests the desktop default and zero requests no expiry.</summary>
    public int Expiry { get; init; } = -1;

    private readonly byte? _urgency;

    /// <summary>Gets the optional urgency, from zero for low to two for critical.</summary>
    public byte? Urgency
    {
        get => _urgency;
        init
        {
            if (value > 2) { throw new ArgumentOutOfRangeException(nameof(value)); }
            _urgency = value;
        }
    }

    /// <summary>Gets whether to offer activation by clicking the notification itself.</summary>
    public bool Activate { get; init; }

    internal DesktopNotice Snapshot(uint replace)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Expiry, -1);
        ArgumentNullException.ThrowIfNull(Body);
        ArgumentNullException.ThrowIfNull(Buttons);
        var buttons = Buttons.ToArray();
        foreach (var button in buttons) { ArgumentException.ThrowIfNullOrWhiteSpace(button); }
        return new(replace, Title, Body, Icon, buttons, Sound, Expiry, Urgency, Activate)
        {
            ApplicationName = ApplicationName ?? AppDomain.CurrentDomain.FriendlyName,
        };
    }
}

/// <summary>A desktop notification action or dismissal.</summary>
/// <param name="Closed">Whether the desktop dismissed this notification.</param>
/// <param name="Button">The numbered action, or zero for default activation or dismissal.</param>
public readonly record struct DesktopNotificationEvent(bool Closed, int Button)
{
    internal NotificationActivation? Activation { get; init; }

    /// <summary>Asks the desktop to activate a window on behalf of this notification action.</summary>
    public ValueTask<Result<PlatformException>> RequestActivationAsync(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Closed) { return new(new Result<PlatformException>(new PlatformException("Dismissal cannot activate a window."))); }
        return Activation is { } activation ? new(activation.Request(window)) : window.RequestActivationAsync();
    }
}

internal sealed class NotificationActivation(Application application, string token)
{
    private string? _token = token;

    internal Result<PlatformException> Request(Window window)
    {
        if (window.Host?.Application != application || _token is not { } available)
        {
            return new(new PlatformException("The notification action has no activation authority for this window."));
        }
        _token = null;
        return window.RequestDesktopActivation(available);
    }
}

/// <summary>The notification service of a running application.</summary>
public sealed class DesktopNotifications
{
    private readonly Application _application;
    private readonly HashSet<DesktopNotification> _live = [];

    internal DesktopNotifications(Application application) => _application = application;

    internal IDesktopNotifications? Provider => _application.RunningServices.DesktopNotifications;

    /// <summary>Reads the features of the currently available desktop service or returns its refusal.</summary>
    public async ValueTask<Result<NotificationFeatures, PlatformException>> ReadFeaturesAsync()
    {
        if (Provider is not { } provider || await ReadFeaturesAsync(provider) is not { } features)
        {
            return new(new PlatformException("Desktop notifications are unavailable."));
        }
        return new(features);
    }

    internal static async ValueTask<NotificationFeatures?> ReadFeaturesAsync(IDesktopNotifications provider) =>
        await provider.ReadFeaturesAsync() is { } features ? features | NotificationFeatures.Expiry : null;

    /// <summary>Requests a desktop notification and returns the handle used to update or dismiss it.</summary>
    /// <param name="options">The content to submit to the desktop.</param>
    /// <param name="receive">Receives desktop actions and dismissal on the application thread.</param>
    public async ValueTask<Result<DesktopNotification, PlatformException>> ShowAsync(
        DesktopNotificationOptions options, Action<DesktopNotificationEvent>? receive = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var notice = options.Snapshot(0);
        if (Provider is not { } provider || await provider.ReadFeaturesAsync() is null)
        {
            return new(new PlatformException("Desktop notifications are unavailable."));
        }
        return await ShowAsync(provider, notice, receive);
    }

    internal async ValueTask<Result<DesktopNotification, PlatformException>> ShowAsync(
        IDesktopNotifications provider, DesktopNotice notice, Action<DesktopNotificationEvent>? receive)
    {
        var handle = new DesktopNotification(_application, provider);
        var issued = await handle.IssueAsync(notice, receive);
        if (!issued.IsSuccess) { return new(issued.Error); }
        _live.Add(handle);
        return new(handle);
    }

    internal void Retire(DesktopNotification notice) => _live.Remove(notice);

    internal void End()
    {
        foreach (var notice in _live) { notice.Forget(unregister: false); }
        _live.Clear();
    }
}

/// <summary>A desktop notification accepted by the system.</summary>
public sealed class DesktopNotification
{
    private const int _initialExpiryRetryMilliseconds = 100;
    private const int _maxExpiryRetryMilliseconds = 2_000;
    private readonly Application _application;
    private readonly IDesktopNotifications _provider;
    private Action<DesktopNotificationEvent>? _receive;
    private uint _id;
    private long _generation;
    private long _sequence;
    private long _issuingGeneration;
    private List<NoticeEvent>? _earlyEvents;
    private TimerQueue.Deadline? _expiry;
    private int _expiryRetryMilliseconds;
    private bool _expiryDue;
    private bool _closedWhileReplacing;
    private bool _pending;

    internal DesktopNotification(Application application, IDesktopNotifications provider)
    {
        _application = application;
        _provider = provider;
    }

    /// <summary>Requests replacement of the current notification in the desktop service.</summary>
    public ValueTask<Result<PlatformException>> UpdateAsync(DesktopNotificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return UpdateAsync(options.Snapshot(0), _receive);
    }

    internal ValueTask<Result<PlatformException>> UpdateAsync(
        DesktopNotice notice, Action<DesktopNotificationEvent>? receive)
    {
        if (!CanChange())
        {
            return new(new Result<PlatformException>(new PlatformException("This notification cannot be updated.")));
        }
        return IssueAsync(notice with { Replace = _id }, receive);
    }

    /// <summary>Requests dismissal of the notification and retires its callback on acceptance.</summary>
    public ValueTask<Result<PlatformException>> DismissAsync() => DismissAsync(report: false);

    private async ValueTask<Result<PlatformException>> DismissAsync(bool report)
    {
        if (!CanChange()) { return new(new PlatformException("This notification cannot be dismissed.")); }
        _pending = true;
        try
        {
            bool closed = await _provider.CloseAsync(_id);
            if (_id == 0) { return default; }
            if (!closed)
            {
                return new(new PlatformException("The desktop refused to dismiss this notification."));
            }
            var receive = report ? _receive : null;
            Forget();
            receive?.Invoke(new(true, 0));
            return default;
        }
        finally { FinishOperation(); }
    }

    internal async ValueTask<Result<PlatformException>> IssueAsync(
        DesktopNotice notice, Action<DesktopNotificationEvent>? receive)
    {
        _pending = true;
        long generation = _issuingGeneration = ++_sequence;
        try
        {
            uint? accepted = await _provider.ShowAsync(notice,
                ev => _application.Posts.Post(new PostedWork(() => Report(generation, ev))));
            if (accepted is not { } id)
            {
                return new(new PlatformException("The desktop refused this notification."));
            }
            if (notice.Replace != 0 && _id != notice.Replace)
            {
                await _provider.CloseAsync(id);
                return new(new PlatformException("This notification ended during replacement."));
            }
            CancelExpiry();
            _id = id;
            _generation = generation;
            _receive = receive;
            _closedWhileReplacing = false;
            if (notice.Expiry > 0) { ScheduleExpiry(notice.Expiry); }
            if (_earlyEvents is { } events)
            {
                foreach (var ev in events) { _application.Posts.Post(new PostedWork(() => Report(generation, ev))); }
            }
            return default;
        }
        finally
        {
            _issuingGeneration = 0;
            _earlyEvents = null;
            FinishOperation();
            if (_closedWhileReplacing)
            {
                _closedWhileReplacing = false;
                Report(_generation, new NoticeEvent(true, 0));
            }
        }
    }

    internal void DetachReceiver()
    {
        _receive = null;
        if (_expiry is null && !_expiryDue && !_pending) { Forget(); }
    }

    internal void Forget(bool unregister = true)
    {
        CancelExpiry();
        if (_id != 0) { _provider.Forget(_id); }
        _id = 0;
        _receive = null;
        if (unregister) { _application.Notifications.Retire(this); }
    }

    private void ScheduleExpiry(int milliseconds)
    {
        long ticks = (long)(milliseconds / 1000d * _application.Time.TimestampFrequency);
        _expiry = _application.Timers.Schedule(ExpireAsync, _application.Timestamp + ticks);
    }

    private void CancelExpiry()
    {
        _expiry?.Cancel();
        _expiry = null;
        _expiryRetryMilliseconds = 0;
        _expiryDue = false;
    }

    private void FinishOperation()
    {
        _pending = false;
        if (!_expiryDue) { return; }
        _expiryDue = false;
        ScheduleExpiry(0);
    }

    private async ValueTask ExpireAsync()
    {
        _expiry = null;
        // An accepted replacement supplies its own deadline. A refused update still owes the old one.
        _expiryDue = _pending;
        if (_pending) { return; }

        long generation = _generation;
        var dismissed = await DismissAsync(report: true);
        if (dismissed.IsSuccess || _id == 0 || _generation != generation) { return; }

        _expiryRetryMilliseconds = Math.Clamp(_expiryRetryMilliseconds * 2,
            _initialExpiryRetryMilliseconds, _maxExpiryRetryMilliseconds);
        ScheduleExpiry(_expiryRetryMilliseconds);
    }

    private bool CanChange() =>
        ReferenceEquals(_application.RunningServices.DesktopNotifications, _provider) && _id != 0 && !_pending;

    private void Report(long generation, NoticeEvent ev)
    {
        if (generation == _issuingGeneration && generation != _generation)
        {
            (_earlyEvents ??= []).Add(ev);
            return;
        }
        if (_id == 0 || generation != _generation) { return; }
        if (_issuingGeneration != 0)
        {
            if (ev.Closed) { _closedWhileReplacing = true; }
            if (_closedWhileReplacing) { return; }
        }
        var receive = _receive;
        if (ev.Closed) { Forget(); }
        receive?.Invoke(new(ev.Closed, ev.Button)
        {
            Activation = !ev.Closed && ev.ActivationToken is { Length: > 0 } token
                ? new NotificationActivation(_application, token) : null,
        });
    }
}
