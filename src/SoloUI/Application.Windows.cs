using SoloUI.Platform;

namespace SoloUI;

public sealed partial class Application
{
    /// <summary>Artwork assigned to main windows and dialogs without their own icon when shown.</summary>
    public Drawing.Icon? DefaultWindowIcon { get; init; }

    /// <summary>Linux desktop file name without the .desktop suffix, used for X11 WM_CLASS and Wayland app_id.</summary>
    public string? DesktopFileId { get; init; }

    /// <summary>Shows <paramref name="window"/> through the platform.</summary>
    /// <returns>Success, also when already shown, or the system's refusal to create the native window.</returns>
    internal Result<PlatformException> ShowWindow(Window window) =>
        ShowWindow(window, null, null, null, out var refusal) == WindowShowing.Refused && refusal is { } error
            ? new Result<PlatformException>(error)
            : default;

    private static void AbandonProvisional(Window window, WindowHost host)
    {
        if (window.Host == host)
        {
            window.Host = null;
        }

        host.Frame.Dispose();
    }

    /// <summary>
    /// Shows <paramref name="window"/>, parented to <paramref name="ownerNative"/> when it is a dialog of
    /// <paramref name="owner"/>, whose host and native window must stay exactly these through the window's measurement.
    /// </summary>
    /// <returns>Whether the window was shown, abandoned by application code while measuring, or refused by the system.</returns>
    internal WindowShowing ShowWindow(
        Window window, Window? owner, WindowHost? ownerHost, IPlatformWindow? ownerNative, out PlatformException? refusal)
    {
        if (_ended)
        {
            throw new InvalidOperationException("The application is closing its native showings.");
        }

        refusal = null;
        if (window.Host is not null)
        {
            return WindowShowing.Abandoned;
        }

        if (window is GPUWindow && GPUDisplay.IsActive)
        {
            refusal = new PlatformException("Use Dispatcher.Post to show another GPUWindow after the graphics callback returns.");
            return WindowShowing.Refused;
        }

        if (window.Icon == null && DefaultWindowIcon != null) window.Icon = DefaultWindowIcon;
        // Section 12: the window measures its content against a provisional host at its owner's scale, so text sizes a
        // content-sized window as it will be shown; the native window comes after.
        var host = new WindowHost(this, window) { OwnerHost = ownerHost, ProvisionalScale = owner?.OwnSurface.Scale ?? 1f };
        host.ChangeZoom(window.Zoom);
        window.Host = host;
        try
        {
            return AcquireWindowShowing(window, host, owner, ownerHost, ownerNative, out refusal);
        }
        catch (Exception failure)
        {
            var failures = default(CleanupFailures);
            failures.Add(failure);
            failures.Add(CloseCapturing(host));
            AbandonProvisional(window, host);
            failures.ThrowIfAny();
            throw;
        }
    }

    private WindowShowing AcquireWindowShowing(
        Window window, WindowHost host, Window? owner, WindowHost? ownerHost, IPlatformWindow? ownerNative,
        out PlatformException? refusal)
    {
        refusal = null;
        var requested = window.RequestedSize(System.Drawing.SizeF.Empty);
        // Measuring runs application code, which may have closed, disposed or shown the window, or closed, disposed or
        // reshown its owner, meanwhile; only an opening still the window's own, above that very owner, goes on, and an
        // abandoned one leaves nothing behind.
        if (window.Host != host || window.IsDisposingOrDisposed || !OwnsWindowShowing(owner, ownerHost, ownerNative))
        {
            AbandonProvisional(window, host);
            return WindowShowing.Abandoned;
        }

        bool hasStartupState = window.TryGetRequestedState(out var startup);
        var options = new WindowOptions(
            window.Title,
            host.ToSystem(requested),
            host.ToSystem(window.MinimumSize),
            host.ToSystem(window.MaximumSize),
            Resizable: true,
            Owner: ownerNative,
            Icon: window.Icon,
            PreferClientDecorations: window.PreferClientDecorations,
            HostCaption: window.CaptionContent is not null,
            NativeCaptionMinimumSize: host.ToSystem(window.NativeCaptionMinimumSize), LaunchIdentity: window.LaunchIdentity,
            TrackDesktopPlacement: window.TrackDesktopPlacement, StartupPlacement: window.StartupPlacement,
            StartMaximized: hasStartupState && startup == WindowState.Maximized,
            StartMinimized: hasStartupState && startup == WindowState.Minimized,
            ShowWithoutActivation: window.ShowWithoutActivation)
        {
            Backdrop = window.Backdrop,
            DesktopFileId = DesktopFileId,
            PaintHostedCaptionButtons = window.CaptionBackgroundGradient is not null,
            MacWindowCycleGroup = window.MacWindowCycleGroup,
            DesktopSession = window.DesktopSession,
        };
        var workspace = (ownerNative as DesktopChild)?.Desktop;
        if (workspace is null && !OperatingSystem.IsBrowser() && owner is { HostOwnedWindows: true } && ownerHost is not null)
        {
            workspace = ownerHost.Desktop ??= new DesktopWindows(ownerHost);
        }
        var created = workspace is null ? Platform.CreateWindow(options, host)
            : new Result<IPlatformWindow, PlatformException>(new DesktopChild(workspace, host, options));
        if (!created.IsSuccess)
        {
            AbandonProvisional(window, host);
            refusal = created.Error;
            return WindowShowing.Refused;
        }

        host.Surface = created.Value;
        if (window.Host != host || host.IsRetiring || !OwnsWindowShowing(owner, ownerHost, ownerNative))
        {
            DisposeNativeCapturing(host).ThrowIfAny();
            AbandonProvisional(window, host);
            return WindowShowing.Abandoned;
        }

        if (window is GPUWindow gpu)
        {
            try
            {
                host.Graphics = new GPUDisplay(gpu, created.Value as IGraphicsWindow ??
                    throw new NotSupportedException("This backend has no OpenGL window support."));
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or DllNotFoundException
                or EntryPointNotFoundException)
            {
                DisposeNativeCapturing(host).ThrowIfAny();
                AbandonProvisional(window, host);
                refusal = new PlatformException("Unable to create an OpenGL 4.1 window.", error);
                return WindowShowing.Refused;
            }
        }

        _hosts.Add(host);
        QueuePersonalizationRestore(window);
        var surface = created.Value;
        if (window.IsModalBlocked)
        {
            surface.SetModalBlocked(true);
        }

        if (window.Host != host || host.IsRetiring)
        {
            return WindowShowing.Abandoned;
        }

        window.RefreshBackdrop();
        surface.SetCaptionDark(window.ResolvedTheme.PrefersLightCaptionGlyphs);
        surface.Show();
        if (window.Host == host && !host.IsRetiring)
        {
            window.IssueRequestedState(surface);
        }

        return window.Host == host && !host.IsRetiring ? WindowShowing.Shown : WindowShowing.Abandoned;
    }

    private static bool OwnsWindowShowing(Window? owner, WindowHost? host, IPlatformWindow? native) =>
        owner is null || (owner.Host == host && host is { IsRetiring: false } &&
            host.Surface == native && !owner.IsDisposingOrDisposed);

    /// <summary>Destroys <paramref name="window"/>'s native window after its closing was accepted.</summary>
    internal void WindowClosed(Window window) => WindowClosedCapturing(window).ThrowIfAny();

    internal CleanupFailures WindowClosedCapturing(Window window)
    {
        if (window.Host is not { } host || host.IsRetiring)
        {
            return default;
        }

        // Section 19: closing a window closes and disposes its popups first, as every host close does.
        var failures = CloseCapturing(host);
        if (window == _mainWindow && _independentWindows is { } windows)
        {
            _mainWindow = windows.FirstOrDefault(candidate => candidate.Host is { IsRetiring: false });
        }
        else if (window == _mainWindow)
        {
            // Closing the main window closes the others and ends the run, even when closing one of them failed; popups close
            // through their own path, children first, so their chains and Closed events stay true.
            _mainWindow = null;
            foreach (var other in _hosts.ToArray())
            {
                failures.Add(RetireHostCapturing(other));
            }
        }

        return failures;
    }

    internal CleanupFailures RetireHostCapturing(WindowHost host) => host.Offscreen is { } offscreen ? offscreen.Retire() :
        host.Popup is { } popup ? popup.CloseForCapturing(PopupCloseReason.OwnerClosed) : CloseCapturing(host);

    // Section 7: size, scale and state apply outside the input queue, before this pass's input, even while a route waits.
    // Section 26: tears the host down completely even when a gesture callback throws while the surface retires; the
    // failures are returned for the caller to rethrow after its own owed steps.
    private CleanupFailures CloseCapturing(WindowHost host)
    {
        // Section 19: a window's popups close and are disposed before it on every path, closing the main window and ending
        // the run included, since the system ends a popup with its owner.
        // Section 5: its dialogs close before it too, with Cancel.
        if (host.IsRetiring)
        {
            return default;
        }

        var popupFailures = host.BeginRetirement();
        if (_audio is { } audio) { popupFailures.Capture(host, audio.RetireMedia); }
        if (host.Window is { } window && host.Root.Host == host)
        {
            foreach (var other in _hosts.ToArray())
                if (other.Offscreen is { } presentation && other.Root.Owner == window)
                    popupFailures.Add(presentation.Retire());
            foreach (var dialog in window.TakeDialogsForOwnerClose())
            {
                if (dialog.Host is { } dialogHost)
                {
                    popupFailures.Add(CloseCapturing(dialogHost));
                }
            }

            foreach (var child in _hosts.ToArray())
            {
                if (child.OwnerHost == host) { popupFailures.Add(CloseCapturing(child)); }
            }
            popupFailures.Add(window.Popups.CloseAllCapturing(PopupCloseReason.OwnerClosed));
        }

        if (!_hosts.Remove(host))
        {
            // Edge case: a provisional host whose window closed while measuring; the opening finds it gone and abandons.
            if (host.Root.Host == host)
            {
                host.Root.Host = null;
            }

            return popupFailures;
        }

        var failures = default(CleanupFailures);
        try
        {
            host.Window?.RetireDesignSurface();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            host.Window?.ClearDialogModality();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        failures.Add(host.SettleContinuingPointerRelease());
        failures.Add(host.Root.Router.RetireSurface());
        failures.Add(host.Root.ChangeFocusCapturing(null));
        host.Root.ScrollMoves.Clear();
        host.Root.Host = null;
        host.Root.StopTimersInTree();
        host.Frame.Dispose();
        if (host.Popup is null)
        {
            failures.Add(DisposeNativeCapturing(host));
        }

        try
        {
            host.Window?.EndDialog();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            host.Root.TextSelection.Retire();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        if (host.Window?.ShowingRetired is { } retired)
        {
            failures.Capture(retired, static notify => notify());
        }

        // The popups' failures came first; the caller reports them all once every host it closes is gone.
        popupFailures.Add(failures);
        return popupFailures;
    }

    internal static CleanupFailures DisposeNativeCapturing(WindowHost host)
    {
        var failures = default(CleanupFailures);
        failures.Capture(host, static current => current.SettleDrop());
        var native = host.Native;
        if (host.Graphics is { } gpu)
        {
            host.Graphics = null;
            failures.Capture(gpu, static display => display.Dispose());
        }
        host.Surface = null;
        try
        {
            native?.Dispose();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        return failures;
    }

    /// <summary>Starts presenting and routing for a popup's host, whose native popup was created.</summary>
    internal void AddPopupHost(WindowHost host) => _hosts.Add(host);

    // Native owners settle their viewport geometry before their in-memory presentations run.
    internal void AddOffscreenHost(WindowHost host) => _hosts.Insert(0, host);

    /// <summary>Ends a popup's host as a closing window's ends: its gestures, frame and native popup.</summary>
    internal CleanupFailures ClosePopupHost(WindowHost host) => CloseCapturing(host);

}
