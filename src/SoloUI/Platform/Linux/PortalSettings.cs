using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// The composed bus owner routes its borrowed signals here and calls Pump between
// turns. This object neither installs its own event loop nor invokes a UI sink.
[SupportedOSPlatform("linux")]
internal sealed class PortalSettings(DbusClient bus, LinuxDesktopPreferences initialPreferences, SystemAppearance initialAppearance)
    : IDisposable
{
    private readonly DbusClient _bus = bus ?? throw new ArgumentNullException(nameof(bus));
    private DbusCall? _subscription;
    private DbusCall? _read;
    private bool _begun;
    private bool _changed;
    private bool _schemeChangedDuringRead;
    private bool _accentChangedDuringRead;
    private int _preferencesChangedDuringRead;

    internal SystemAppearance Appearance { get; private set; } = initialAppearance;

    internal LinuxDesktopPreferences Preferences { get; private set; } = initialPreferences;

    internal Exception? Error { get; private set; }

    internal bool Initialized { get; private set; }

    internal void Begin()
    {
        if (_begun)
        {
            throw new InvalidOperationException("The portal settings subscription already started.");
        }

        _begun = true;
        var created = DbusMessage.CreateCall("org.freedesktop.DBus\0"u8, "/org/freedesktop/DBus\0"u8,
            "org.freedesktop.DBus\0"u8, "AddMatch\0"u8);
        if (!created.IsSuccess)
        {
            Error = created.Error;
            BeginRead();
            return;
        }

        using var request = created.Value;
        var writer = request.Append();
        if (!writer.String("type='signal',sender='org.freedesktop.portal.Desktop',path='/org/freedesktop/portal/desktop',"
            + "interface='org.freedesktop.portal.Settings',member='SettingChanged'"))
        {
            Error = new PlatformException("The portal settings match could not be written.");
            BeginRead();
            return;
        }

        _subscription = Queue(request);
        if (_subscription is null)
        {
            BeginRead();
        }
    }

    internal void Refresh()
    {
        ReleaseCall(_read);
        _read = null;
        Initialized = false;
        Error = null;
        if (_begun && _subscription is null)
        {
            BeginRead();
        }
    }

    public void Dispose()
    {
        ReleaseCall(_subscription);
        _subscription = null;
        ReleaseCall(_read);
        _read = null;
    }

    private static void ReleaseCall(DbusCall? call)
    {
        if (TryResult(call, out var result))
        {
            if (result.IsSuccess)
            {
                result.Value.Dispose();
            }
        }
        else
        {
            call?.Cancel();
        }
    }

    internal void Pump()
    {
        if (TryResult(_subscription, out var result))
        {
            _subscription = null;
            if (result.IsSuccess)
            {
                result.Value.Dispose();
            }
            else
            {
                Error = result.Error;
            }

            BeginRead(); // Install the match before the initial snapshot request.
        }

        if (!TryResult(_read, out var completed))
        {
            return;
        }

        _read = null;
        Initialized = true;
        if (!completed.IsSuccess)
        {
            Error = completed.Error;
            return;
        }

        using var reply = completed.Value;
        if (!PortalAppearance.TryReadAll(reply, out var appearance))
        {
            Error = new PlatformException("The portal settings snapshot has an invalid signature.");
            return;
        }

        if (PortalDesktopPreferences.TryReadAll(reply, Preferences, _preferencesChangedDuringRead, out var preferences))
        {
            Preferences = preferences;
        }

        // A setting signalled after ReadAll was queued wins over its snapshot,
        // including a portal that assembled the reply before emitting the signal.
        Update(new SystemAppearance(_schemeChangedDuringRead ? Appearance.IsDark : appearance.IsDark,
            _accentChangedDuringRead ? Appearance.Accent : appearance.Accent));
        // A replacement provider's confirmed default may differ from the previous provider's last appearance.
        _changed = true;
    }

    private static bool TryResult(DbusCall? call, out Result<DbusMessage, Exception> result)
    {
        if (call is not null)
        {
            var pending = call.Completion;
            if (pending.IsCompletedSuccessfully)
            {
                result = pending.Result;
                return true;
            }
        }

        result = default;
        return false;
    }

    internal void OnSignal(DbusMessage message)
    {
        if (!message.IsSignal("org.freedesktop.portal.Settings\0"u8, "SettingChanged\0"u8)
            || !string.Equals(message.Path, "/org/freedesktop/portal/desktop", StringComparison.Ordinal))
        {
            return;
        }

        var reader = message.Read();
        if (!reader.TryString(out string name) || !reader.TryString(out string key)
            || reader.Type != 'v' || !reader.TryContainer(out var value) || reader.Type != 0)
        {
            return;
        }

        if (string.Equals(name, PortalDesktopPreferences.Namespace, StringComparison.Ordinal))
        {
            var preferences = Preferences;
            if (PortalDesktopPreferences.Apply(key, ref value, ref preferences))
            {
                Preferences = preferences;
                if (_read is not null)
                {
                    _preferencesChangedDuringRead |= LinuxDesktopPreferences.KeyMask(key);
                }
            }

            return;
        }

        if (!string.Equals(name, PortalAppearance.Namespace, StringComparison.Ordinal))
        {
            return;
        }

        var appearance = Appearance;
        if (!PortalAppearance.Apply(key, ref value, ref appearance))
        {
            return;
        }

        if (_read is not null)
        {
            _schemeChangedDuringRead |= string.Equals(key, "color-scheme", StringComparison.Ordinal);
            _accentChangedDuringRead |= string.Equals(key, "accent-color", StringComparison.Ordinal);
        }

        Update(appearance);
    }

    internal bool TakeChange(out SystemAppearance appearance)
    {
        appearance = Appearance;
        bool changed = _changed;
        _changed = false;
        return changed;
    }

    private void BeginRead()
    {
        _schemeChangedDuringRead = false;
        _accentChangedDuringRead = false;
        _preferencesChangedDuringRead = 0;
        var created = DbusMessage.CreateCall("org.freedesktop.portal.Desktop\0"u8, "/org/freedesktop/portal/desktop\0"u8,
            "org.freedesktop.portal.Settings\0"u8, "ReadAll\0"u8);
        if (!created.IsSuccess)
        {
            Error = created.Error;
            Initialized = true;
            return;
        }

        using var request = created.Value;
        var writer = request.Append();
        if (!writer.Open('a', "s\0"u8, out var namespaces))
        {
            Error = new PlatformException("The portal settings namespaces could not be allocated.");
            Initialized = true;
            return;
        }

        try
        {
            if (!namespaces.String(PortalAppearance.Namespace) || !namespaces.String(PortalDesktopPreferences.Namespace)
                || !writer.Close(ref namespaces))
            {
                Error = new PlatformException("The portal settings namespaces could not be written.");
                Initialized = true;
                return;
            }

            _read = Queue(request);
            Initialized = _read is null;
        }
        finally
        {
            if (namespaces.IsOpen)
            {
                writer.Abandon(ref namespaces);
            }
        }
    }

    private DbusCall? Queue(DbusMessage request)
    {
        var queued = _bus.Queue(request, TimeSpan.FromSeconds(5));
        if (queued.IsSuccess)
        {
            return queued.Value;
        }

        Error = queued.Error;
        return null;
    }

    private void Update(SystemAppearance appearance)
    {
        if (Appearance != appearance)
        {
            Appearance = appearance;
            _changed = true;
        }
    }
}
