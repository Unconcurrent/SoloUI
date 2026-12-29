using SoloUI.Platform;

namespace SoloUI;

public sealed partial class Application
{
    private IReadOnlyList<Window>? _independentWindows;
    private Func<bool>? _keepIndependentRun;
    private bool _inRunLifetime;
    private bool _hosted;
    private bool _drainingHosted;

    /// <summary>Runs the application until <paramref name="mainWindow"/> closes, showing it first.</summary>
    /// <param name="mainWindow">The main window; closing it closes the other windows and ends the run.</param>
    /// <returns>Success after normal close, or the expected platform or essential-resource failure that ended the run.</returns>
    /// <exception cref="InvalidOperationException">
    /// The application already ran or is running, or this is not the thread that created it.
    /// </exception>
    /// <remarks>An exception that application code threw and no <see cref="UnhandledException"/> handler handled is rethrown.</remarks>
    public Result<Exception> Run(Window mainWindow) => RunCore(mainWindow, null);

    internal Result<Exception> RunIndependentWindows(IReadOnlyList<Window> windows, Func<bool>? keepAlive = null) =>
        RunCore(windows[0], null, windows, keepAlive);

    private Result<Exception> RunCore(Window mainWindow, PersonalizationStore? personalization, IReadOnlyList<Window>? windows = null,
        Func<bool>? keepAlive = null)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        VerifyCanRun();
        mainWindow.VerifyPartOwnerAccess();
        Personalization = personalization;
        _independentWindows = windows;
        _keepIndependentRun = keepAlive;
        _inRunLifetime = true;
        try { return RunDesktopAndRetire(mainWindow); }
        finally
        {
            _independentWindows = null;
            _keepIndependentRun = null;
            _inRunLifetime = false;
        }
    }

    private Result<Exception> RunDesktopAndRetire(Window mainWindow)
    {
        var failures = default(CleanupFailures);
        var cleanup = default(CleanupFailures);
        Exception? refusal = null;
        try
        {
            refusal = RunDesktop(mainWindow);
            if (Boundary.TakeFailure() is { } reported)
            {
                failures.Add(reported);
            }
        }
        catch (ResourceUnavailableException failure) when (failure.IsFrameworkFailure)
        {
            // Initial measurement can fail after default font readiness but before the first loop pass.
            refusal = failure;
            if (Boundary.TakeFailure() is { } reported)
            {
                failures.Add(reported);
            }
        }
        catch (Exception failure)
        {
            if (Boundary.TakeFailure() is { } reported)
            {
                failures.Add(reported);
            }

            failures.Add(failure);
        }
        finally
        {
            cleanup = EndRunningAndRelease();
        }

        if (Boundary.TakeFailure() is { } late)
        {
            cleanup.Add(late);
        }

        if (failures.HasFailures || cleanup.HasFailures)
        {
            if (refusal is not null)
            {
                failures.Add(refusal);
            }

            failures.Add(cleanup);
            failures.ThrowIfAny();
        }

        return refusal is null ? default : new Result<Exception>(refusal);
    }

    private Exception? RunDesktop(Window mainWindow)
    {
        if (_selectNative)
        {
            var selected = PlatformSelection.CreateNative(Backend);
            if (!selected.IsSuccess)
            {
                return selected.Error;
            }

            _platform = selected.Value;
            _ownsPlatform = true;
        }

        if (_platform is null)
        {
            return _unavailable ?? new PlatformException("No SoloUI backend is available for this system.");
        }

        if (StartPlatform() is { } failure)
        {
            return failure;
        }

        _mainWindow = mainWindow;
        var preferenceFailure = Personalization?.Load();
        var refused = ShowWindow(mainWindow).Error;
        if (refused is null && _independentWindows is { } windows)
        {
            for (int index = 1; index < windows.Count; index++)
            {
                if (ShowWindow(windows[index]).Error is { } error)
                {
                    Boundary.Observe(ReportRetiredActionFailureAsync(mainWindow, error));
                }
            }
        }
        if (preferenceFailure is not null)
        {
            Boundary.Observe(ReportRetiredActionFailureAsync(mainWindow, preferenceFailure));
        }
        while (refused is null && ShouldContinueRunning)
        {
            long deadline = HasPendingDispatch ? Timestamp : Timers.NextDeadline;
            foreach (var host in _hosts)
            {
                // A post or timer can enqueue input after this window's turn. Waiting for
                // another native event would strand it, even on a completely idle desktop.
                if (host.HasProcessableInput || host.HasDragRefusals)
                {
                    deadline = Timestamp;
                    break;
                }
                deadline = Math.Min(deadline, host.GraphicsDeadline);
            }
            RunPass(deadline);
        }

        return (Exception?)_resourceError ?? refused ?? _connectionError;
    }

    // The host supplies the event loop and may mount several roots during the one Application lifetime.
    internal Result<Exception> BeginHostedRun()
    {
        VerifyCanRun();
        _hosted = true;
        Exception? refusal;
        try
        {
            refusal = _platform is null ? new PlatformException("No hosted platform is available.") : StartPlatform();
        }
        catch (Exception failure)
        {
            var failures = default(CleanupFailures);
            failures.Add(failure);
            failures.Add(RetireHostedApplication());
            failures.ThrowIfAny();
            throw;
        }

        if (refusal is null) { return default; }

        var cleanup = RetireHostedApplication();
        if (cleanup.HasFailures)
        {
            var failures = default(CleanupFailures);
            failures.Add(refusal);
            failures.Add(cleanup);
            failures.ThrowIfAny();
        }
        return new(refusal);
    }

    internal void EndHostedRun()
    {
        ThrowIfNotOwningThread();
        if (_inRunLifetime) { return; }
        if (IsRunning) { RetireHostedApplication().ThrowIfAny(); }
        else { Dispose(); }
    }

    private CleanupFailures RetireHostedApplication()
    {
        var failures = EndRunningAndRelease();
        failures.Capture(this, static app => app.Dispose());
        return failures;
    }

    internal void RunHostedUntilIdle(Func<bool> platformHasEvents, long? timerCutoff = null)
    {
        if (!IsRunning) { return; }
        bool wasDraining = _drainingHosted;
        _drainingHosted = true;
        try { DrainUntilIdle(platformHasEvents, timerCutoff); }
        catch (Exception failure) when (HasRunFailure)
        {
            var failures = default(CleanupFailures);
            failures.Add(failure);
            // The terminal failure is already captured. Retirement can report distinct cleanup failures.
            _ = Boundary.TakeFailure();
            failures.Add(RetireHostedApplication());
            failures.ThrowIfAny();
            throw;
        }
        finally { _drainingHosted = wasDraining; }
    }

    internal void WakeForHostedFrame()
    {
        // A hosted drain consumes dirty surfaces even when the request came from a provider arrival.
        if (_hosted && !_drainingHosted && !_inPass && !HostedDispatchStopped) { Wake(); }
    }

    internal bool IsHosted => _hosted;
    internal bool HostedDispatchStopped => _hosted && (_ended || HasRunFailure);

    private bool HasRunFailure => _connectionError is not null || _resourceError is not null || Boundary.HasFailed;

    private void ThrowHostedFailure()
    {
        if (!_hosted) { return; }
        Boundary.ThrowIfFailed();
        if (_resourceError is { } resource) { throw resource; }
        if (_connectionError is { } connection) { throw connection; }
    }

    private void VerifyCanRun()
    {
        ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started || _inRunLifetime)
        {
            // Once-only comes before any platform outcome, including a run that could not start.
            throw new InvalidOperationException("An application runs once.");
        }
    }

    private ResourceUnavailableException? StartPlatform()
    {
        BeginRunning(testScope: false, observeSetup: false);
        // Platform.Start precedes platform service access. The first showing and setup continuations wait for fonts.
        _resourceError = FontResources.PrepareEssentialResources().Error;
        if (_resourceError is null)
        {
            _servicesReady = true;
            ObservePendingSetup();
        }
        return _resourceError;
    }

    private bool ShouldContinueRunning => !HasRunFailure && (_mainWindow is not null || _testScope == this ||
        _keepIndependentRun is { } keepAlive && (keepAlive() || _hosts.Any(host => host.Window is not null && !host.IsRetiring)));

    /// <summary>Asks every window to close, honouring their <c>Closing</c> handlers; the run ends when the main window closes.</summary>
    public void Exit()
    {
        ThrowIfNotOwningThread();
        if (!IsRunning || _ended)
        {
            throw new InvalidOperationException("Exit requires a running application.");
        }

        foreach (var host in _hosts.ToArray())
        {
            host.RequestCloseFromSystem();
        }
    }

    /// <summary>Starts running on the calling thread, which becomes the UI thread.</summary>
    // Section 6: the application belongs to the thread that made it, where handlers raised before the run queued; that
    // contract comes before any other outcome of running it.
    internal void ThrowIfNotOwningThread()
    {
        if (Environment.CurrentManagedThreadId != _thread)
        {
            throw new InvalidOperationException("This operation requires the thread that created the application.");
        }
    }

    private static void ClaimProcess()
    {
        lock (_creation)
        {
            if (_claimed)
            {
                throw new InvalidOperationException("Dispose the current process Application before creating another.");
            }

            _claimed = true;
        }
    }

    internal void BeginRunning(bool testScope, bool observeSetup = true)
    {
        if (_started)
        {
            throw new InvalidOperationException("An application runs once.");
        }

        ThrowIfNotOwningThread();

        _started = true;
        Platform.Start(new PlatformEvents(this));
        if (_applicationMenu is { } menu)
        {
            // Posted, so that a failure reaches UnhandledException instead of ending the native callback.
            Action? check = menu.CheckForUpdates is { } action ? () => Dispatcher.Post(action) : null;
            Action? about = menu.ShowAbout is { } show ? () => Dispatcher.Post(show) : null;
            Platform.ConfigureApplicationMenu(menu.Name, menu.Version, menu.Copyright, menu.Credits, check, about);
            if (_macMenuBar is { } bar)
            {
                Platform.ConfigureMenuBar(bar, item => Dispatcher.Post(() =>
                {
                    if (item.Bar == bar && bar.Window is { IsActive: true, IsModalBlocked: false })
                        Boundary.Observe(item.InvokeCommandAsync(default, null));
                }));
                _macMenuBar = null;
            }
            _applicationMenu = null;
        }
        // After Start, so that on macOS its first culture read runs inside the start-up autorelease pool.
        RetryRetiredPdfPreviews();
        Dispatcher.SetUIThread(Environment.CurrentManagedThreadId);
        _previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new UISynchronizationContext(Posts, Environment.CurrentManagedThreadId));
        if (testScope)
        {
            _testScope = this;
        }
        else
        {
            _running = this;
        }

        if (observeSetup)
        {
            _servicesReady = true;
            ObservePendingSetup();
        }
    }

    private void ObservePendingSetup()
    {
        // Section 6: handlers that suspended while the application was being built are observed from the run's start.
        foreach (var pending in _pendingBeforeRun)
        {
            Boundary.Observe(new ValueTask(pending));
        }

        _pendingBeforeRun.Clear();
    }

    /// <summary>
    /// Gets the application that exists but has not started running, which keeps setter-raised handlers that suspend until
    /// it runs; null when there is none or it already ran.
    /// </summary>
    internal static Application? NotYetRunning =>
        _madeOnThread is { _started: false, _ended: false } application ? application : null;

    /// <summary>
    /// Gets the synchronization context setter-raised handlers run under before the run starts: continuations after an
    /// await queue on the application's posts and resume on the UI thread once it runs.
    /// </summary>
    internal SynchronizationContext BuildingContext => field ??= new UISynchronizationContext(Posts, _thread);

    /// <summary>Keeps a suspended setter-raised handler until the run starts and observes it.</summary>
    internal void KeepUntilRun(ValueTask pending) => _pendingBeforeRun.Add(pending.AsTask());

    /// <summary>Releases abandoned setup and the process application slot. Call on the owning thread.</summary>
    /// <exception cref="InvalidOperationException">
    /// The application is running or finishing its run. Wait for the run to finish before disposing it.
    /// </exception>
    public void Dispose()
    {
        ThrowIfNotOwningThread();
        if (_disposed)
        {
            return;
        }

        if (_inRunLifetime || (_started && !_ended))
        {
            throw new InvalidOperationException("Wait for the application run to finish before disposing it.");
        }

        _disposed = true;
        GC.SuppressFinalize(this);
        try
        {
            if (!_ended) { EndRunningAndRelease().ThrowIfAny(); }
        }
        finally
        {
            if (_ownsProcessClaim)
            {
                lock (_creation)
                {
                    _claimed = false;
                }
            }
        }
    }

    private CleanupFailures EndWithoutRunning()
    {
        _started = true;
        _ended = true;
        Posts.Stop();
        var failures = default(CleanupFailures);
        if (_audio is { } audio) { failures.Capture(audio, static service => service.End()); }
        CollectPendingSetupFailures(ref failures);
        _unhandledException = default;
        _actionFailed = default;
        ForgetSetup();
        return failures;
    }

    private void CollectPendingSetupFailures(ref CleanupFailures failures)
    {
        foreach (var pending in _pendingBeforeRun)
        {
            if (pending.Exception is { } aggregate)
            {
                foreach (var failure in aggregate.InnerExceptions)
                {
                    failures.Add(failure);
                }
            }
        }

        _pendingBeforeRun.Clear();
    }

    private void ForgetSetup()
    {
        _macMenuBar = null;
        _applicationMenu = null;
        if (_madeOnThread == this)
        {
            _madeOnThread = null;
        }
    }

    // Section 26: ending the run and disposing an owned platform are both owed, whichever fails; the failures are
    // rethrown afterwards in the order they occurred. The platform ends last, once every window is closed.
    private CleanupFailures EndRunningAndRelease()
    {
        bool previous = _inRunLifetime;
        _inRunLifetime = true;
        try
        {
            var failures = default(CleanupFailures);
            try
            {
                if (ReferenceEquals(Current, this))
                {
                    failures.Add(FinishRunning());
                }
                else
                {
                    failures.Add(EndWithoutRunning());
                }
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }

            if (_ownsPlatform && _platform is { } platform)
            {
                failures.Capture(platform, static owned => owned.Dispose());
            }

            _platform = null;
            _mainWindow = null;
            _systemTheme = null;
            ReleaseFontCaches();
            return failures;
        }
        finally { _inRunLifetime = previous; }
    }

    internal void EndRunning() => FinishRunning().ThrowIfAny();

    private CleanupFailures FinishRunning()
    {
        _ended = true;

        // Every window closes and the thread is restored even when closing one fails; the failures are rethrown last.
        var failures = default(CleanupFailures);
        failures.Capture(this, static app => app.StopExportOutput());
        foreach (var host in _hosts.ToArray())
        {
            failures.Add(RetireHostCapturing(host));
            if (Boundary.TakeFailure() is { } reported)
            {
                failures.Add(reported);
            }
        }

        failures.Capture(Notifications, static service => service.End());
        failures.Capture(StatusItems, static service => service.End());
        if (_audio is { } audio) { failures.Capture(audio, static service => service.End()); }
        failures.Capture(this, static app => app.RetirePdfPreviews());

        // The thread gets back whatever context it had before the run, such as a test framework's.
        SynchronizationContext.SetSynchronizationContext(_previousContext);
        _previousContext = null;
        Dispatcher.SetUIThread(-1);
        if (_testScope == this)
        {
            _testScope = null;
        }

        if (_running == this)
        {
            _running = null;
        }

        Posts.Stop();
        CollectPendingSetupFailures(ref failures);
        _unhandledException = default;
        _actionFailed = default;
        ForgetSetup();
        return failures;
    }

}
