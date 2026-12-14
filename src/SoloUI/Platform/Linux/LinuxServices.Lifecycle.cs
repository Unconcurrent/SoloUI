namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxServices
{
    private readonly List<ILinuxPortalInteraction> _interactions = [];
    private LinuxFontDiscovery? _fonts;
    private DbusClient? _bus;
    private readonly LinuxBusPoll _busPoll = new();
    private LinuxDesktopNotifications? _notifications;
    private PortalRequests? _requests;
    private PortalSettings? _settings;
    private ILinuxDesktop? _desktop;
    private SystemAppearance _appearanceBeforeConnect;
    private PlatformException? _busFailure;
    private bool _fontsAttempted;
    private bool _portalAttempted;
    private bool _disposed;

    internal bool AppearanceReady => _settings is null || _settings.Initialized;

    internal long Deadline
    {
        get
        {
            long deadline = long.MaxValue;
            deadline = Math.Min(deadline, _accessibility?.Deadline ?? long.MaxValue);
            foreach (var interaction in _interactions)
            {
                deadline = Math.Min(deadline, interaction.Deadline);
            }

            return deadline;
        }
    }

    internal void Attach(ILinuxDesktop desktop, SystemAppearance appearance)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_desktop is not null)
        {
            throw new InvalidOperationException("Native services already started.");
        }

        _desktop = desktop;
        desktop.Bus = _busPoll;
        _appearanceBeforeConnect = appearance;
    }

    internal void InitializePortal()
    {
        if (!_portalAttempted && _desktop is { } desktop)
        {
            ConnectPortal(desktop);
        }
    }

    private void ConnectPortal(ILinuxDesktop desktop)
    {
        _portalAttempted = true;
        var created = DbusClient.CreateSession(desktop.Time);
        if (!created.IsSuccess)
        {
            _busFailure = created.Error;
            return;
        }

        _bus = created.Value;
        _notifications = new(_bus);
        _busFailure = null;
        _requests = new(_bus);
        _settings = new(_bus, desktop.Preferences, _appearanceBeforeConnect);
        _requests.OwnerChanged = available =>
        {
            if (available)
            {
                _settings.Refresh();
            }
        };
        _bus.Signal = OnSignal;
        _busPoll.Add(_bus);
        _requests.Start();
        _settings.Begin();
    }

    private Result<PortalRequests, PlatformException> PortalForRequest(ILinuxDesktop desktop)
    {
        EndDisconnectedPortal();
        if (_requests is null)
        {
            // Only a new operation retries the transport. No old operation is replayed on the new bus.
            ConnectPortal(desktop);
        }

        return _requests is { } requests ? new(requests)
            : new(_busFailure ?? new PlatformException("The desktop portal is unavailable."));
    }

    private void EndDisconnectedPortal()
    {
        if (_bus?.Failure is { } failure)
        {
            EndPortal(failure).ThrowIfAny();
        }
    }

    internal void Pump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EndDisconnectedPortal();
        _accessibility?.Pump();
        if (_settings is { } settings)
        {
            settings.Pump();
            _desktop?.UpdatePreferences(settings.Preferences);
        }
        // Owner loss is seen before queued methods may start in this pass.
        for (int index = 0; index < _interactions.Count;)
        {
            var interaction = _interactions[index];
            interaction.Pump();
            if (interaction.Finished)
            {
                _interactions.RemoveAt(index);
                interaction.Dispose();
            }
            else
            {
                index++;
            }
        }

        _requests?.Pump();
    }

    internal bool TakeAppearance(out SystemAppearance appearance)
    {
        if (_settings is not null)
        {
            return _settings.TakeChange(out appearance);
        }

        appearance = default;
        return false;
    }

    private void OnSignal(DbusMessage message)
    {
        _requests?.OnSignal(message);
        _settings?.OnSignal(message);
        _notifications?.Signal(message);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failures = EndPortal(new PlatformException("The native portal service owner was disposed."));
        if (_accessibility is { } accessibility) { failures.Capture(accessibility, static owner => owner.Dispose()); }
        failures.Capture(_busPoll, static poll => poll.Dispose());
        if (_desktop is { } desktop) { desktop.Bus = null; }
        var fonts = _fonts;
        _fonts = null;
        try
        {
            fonts?.Dispose();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        failures.ThrowIfAny();
    }

    private CleanupFailures EndPortal(PlatformException failure)
    {
        var bus = _bus;
        var requests = _requests;
        var settings = _settings;
        if (settings is not null)
        {
            _appearanceBeforeConnect = settings.Appearance;
        }

        _bus = null;
        _notifications?.End();
        _notifications = null;
        _requests = null;
        _settings = null;
        _busFailure = failure;
        if (bus is not null)
        {
            _busPoll.Remove(bus);
            bus.Signal = null;
        }

        var failures = requests?.EndOperations(failure) ?? default;
        foreach (var interaction in _interactions)
        {
            failures.Capture((interaction, failure), static state => state.interaction.End(state.failure));
        }

        _interactions.Clear();
        if (settings is not null)
        {
            failures.Capture(settings, static state => state.Dispose());
        }

        if (requests is not null)
        {
            failures.Capture(requests, static state => state.Dispose());
        }

        if (bus is not null)
        {
            failures.Capture(bus, static state => state.Dispose());
        }

        return failures;
    }
}
