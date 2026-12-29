using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Win32.SafeHandles;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Extensions;
using SoloUI.Terminal.Platform.MacOS;
using SoloUI.Terminal.Platform.Windows;
using SoloUI.Terminal.Session;

namespace SoloUI.Terminal;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (RunHelper(args) is int result) { return result; }
        if (OperatingSystem.IsWindows() && args is [var embedding] &&
            (embedding.Equals("-Embedding", StringComparison.OrdinalIgnoreCase) ||
             embedding.Equals("/Embedding", StringComparison.OrdinalIgnoreCase)))
        {
            return RunDelegated();
        }
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (args is ["update"]) { return RunFeedUpdate(); }
            if (args is ["update", "--help"])
            {
                System.Console.WriteLine(OperatingSystem.IsLinux()
                    ? "Usage: soloterm update [SIGNED_RELEASE.zip]" : "Usage: soloterm update");
                return 0;
            }
            if (OperatingSystem.IsLinux() && args is ["update", var package]) { return ReleaseUpdate.Install(package); }
            if (args is ["---show-update-public-key"])
            {
                System.Console.Write(ReleaseUpdate.ReadPublicKey());
                return 0;
            }
            if (args is ["--unpack-signed-update", var destination, var installedVersion])
            {
                return ReleaseUpdate.Unpack(destination, installedVersion);
            }
            if (args is ["--read-initial-release", var metadata])
            {
                return ReleaseUpdate.ReadInitial(metadata);
            }
        }
        if (ExtensionCli.TryRun(args) is { } extensionExit) { return extensionExit; }
        if (WriteInformation(args)) { return 0; }
        var launch = TerminalProfileLoader.ReadLaunch(args, System.Console.Error);
        if (launch is null) { return 2; }

        SafeFileHandle? lease = null;
        if (OperatingSystem.IsLinux() && !ReleaseUpdate.TryAcquireLaunchLease(out lease)) { return 1; }
        using (lease) { return Run(launch, args); }
    }

    private static int? RunHelper(string[] args)
    {
        if (args is [TerminalFaults.ObserverArgument, var process] &&
            int.TryParse(process, System.Globalization.CultureInfo.InvariantCulture, out int pid))
        {
            return TerminalFaults.Observe(pid);
        }
        if (args is [Platform.SessionLink.Argument, var key] && Guid.TryParseExact(key, "N", out var id))
        {
            return RunSessionOwner(id);
        }
        if (OperatingSystem.IsWindows() && args is [WindowsElevatedTabs.HostArgument, ..])
        {
            return RunElevatedTabHost(args);
        }
        return null;
    }

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The dedicated helper entry thread owns the pipe lifetime.")]
    private static int RunElevatedTabHost(string[] args) => WindowsElevatedTabs.RunHelperAsync(args).GetAwaiter().GetResult();

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The explicit update CLI has no UI dispatcher and owns its network lifetime.")]
    private static int RunFeedUpdate() => RunFeedUpdateAsync().GetAwaiter().GetResult();

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The PTY owner runs without an application dispatcher.")]
    private static int RunSessionOwner(Guid key) => Platform.SessionOwner.RunAsync(key).GetAwaiter().GetResult();

    private static async Task<int> RunFeedUpdateAsync()
    {
        using var updates = ApplicationUpdates.Start();
        if (updates is null)
        {
            await System.Console.Error.WriteLineAsync(
                "soloterm update: Run from the current standard installation with signed update support.")
                .ConfigureAwait(false);
            return 1;
        }
        await updates.CheckAsync(CancellationToken.None).ConfigureAwait(false);
        var state = updates.State;
        if (state.Phase == UpdatePhase.Ready)
        {
            await System.Console.Out.WriteLineAsync($"SoloTerm {state.Version} is verified and staged for installation.")
                .ConfigureAwait(false);
            updates.Retire(normalExit: true);
            return 0;
        }
        await System.Console.Out.WriteLineAsync(
            state.Phase == UpdatePhase.Current ? $"SoloTerm {state.Version} is up to date." : state.Error).ConfigureAwait(false);
        return state.Phase == UpdatePhase.Current ? 0 : 1;
    }

    private static bool WriteInformation(string[] args)
    {
        foreach (string argument in args)
        {
            switch (argument)
            {
                case "-e" or "--":
                    return false;
                case "--version":
                    System.Console.WriteLine($"SoloTerm {ReleaseVersion}");
                    return true;
                case "-h" or "--help":
                    System.Console.WriteLine(TerminalProfileLoader.Usage);
                    System.Console.WriteLine("-h, --help shows this help. --version shows the release version.");
                    System.Console.WriteLine("-c, --config FILE|NONE; -d, --directory, --working-directory DIR; --title TEXT");
                    System.Console.WriteLine("--new-window opens a separate instance.");
                    System.Console.WriteLine(ExtensionCli.Usage);
                    System.Console.WriteLine(
                        "-e or -- runs an executable with literal arguments. Use --hold before the command to keep its output.");
                    if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                    {
                        System.Console.WriteLine("update downloads the latest compatible release.");
                        if (OperatingSystem.IsLinux())
                        {
                            System.Console.WriteLine("update SIGNED_RELEASE.zip installs a signed archive.");
                        }
                    }
                    return true;
            }
        }
        return false;
    }

    internal static string ReleaseVersion =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The COM listener must keep the borrowed handles live until forwarding ends.")]
    private static int RunDelegated()
    {
        bool canPresent = WindowsConsoleHandoff.HasInteractiveWindowStation();
        var launch = canPresent ? TerminalProfileLoader.ReadLaunch([], System.Console.Error) : null;
        if (canPresent && launch is null) { return 2; }
        using var broker = launch?.Profile.LaunchBehavior == TerminalLaunchBehavior.NewTab ? TerminalLaunchEndpoint.TryCreate() : null;
        using var listener = new WindowsConsoleHandoff(canPresent, broker is null ? null : Forward);
        WindowsConsoleHandoff.Connection connection;
        try { connection = listener.Receive(); }
        catch (Exception failure) when (failure is TimeoutException or ArgumentException or IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException or DllNotFoundException or
            EntryPointNotFoundException or BadImageFormatException)
        {
            System.Console.Error.WriteLine(failure.Message);
            return 1;
        }
        if (connection.Host is not { } host || launch is null) { return 0; }
        var session = new TerminalSession(host, tracksOriginalClient: true) { RetireWithConsole = true };
        return Run(launch with { Title = connection.Title, Startup = connection.Startup }, [], session);

        TerminalLaunchReply Forward(DelegatedConsole delegated)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(9));
            var request = new TerminalLaunchRequest([], Environment.CurrentDirectory, null, launch?.UserConfigPath,
                delegated, Startup: delegated.Startup);
            return broker!.Forward(request, deadline.Token).GetAwaiter().GetResult();
        }
    }

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The STA entry thread forwards before the dispatcher starts.")]
    private static int Run(TerminalLaunch launch, string[] args, TerminalSession? delegatedSession = null)
    {
        using var application = new Application { QuitOnMacCommandQ = true };
        using var faults = new TerminalFaults(application) { Recovery = SessionRecovery.Location(launch) };
        using var endpoint = TerminalLaunchEndpoint.TryCreate();
        bool canForward = delegatedSession is null && !launch.NewWindow &&
            launch.Profile.LaunchBehavior == TerminalLaunchBehavior.NewTab;
        if (canForward && OperatingSystem.IsLinux() && Forward(existingLinuxOwner: true) is int linuxResult)
        {
            return linuxResult;
        }
        var listener = TryListen();
        if (listener == LaunchListenerState.Occupied && canForward)
        {
            if (Forward(existingLinuxOwner: false) is int forwarded) { return forwarded; }
            listener = TryListen();
        }
        faults.StartObserver();
        using var scripts = ExtensionHost.Start(application);
        using var updates = ApplicationUpdates.Start();
        if (updates is not null) { application.Dispatcher.Post(updates.StartAutomatic); }
        int result = RunWindows(application, launch, delegatedSession, scripts,
            listener == LaunchListenerState.Occupied ? () => TryListen() == LaunchListenerState.Listening : null);
        updates?.Retire(normalExit: result == 0);
        return result;

        int? Forward(bool existingLinuxOwner)
        {
            if (endpoint is null) { return null; }
            string? activationToken = Environment.GetEnvironmentVariable("XDG_ACTIVATION_TOKEN") ??
                Environment.GetEnvironmentVariable("DESKTOP_STARTUP_ID");
            var request = new TerminalLaunchRequest(TerminalProfileLoader.ArgumentsForForwarding(args),
                Environment.CurrentDirectory, activationToken, launch.UserConfigPath);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var send = existingLinuxOwner ? endpoint.ForwardToRunningLinuxOwner(request, deadline.Token)
                : endpoint.Forward(request, deadline.Token);
            var reply = send.GetAwaiter().GetResult();
            if (!reply.Admitted) { return null; }
            if (reply.ActivationError is { } activationError) { System.Console.Error.WriteLine(activationError); }
            if (reply.Error is null)
            {
                if (OperatingSystem.IsWindows()) { WindowsLauncherConsole.ReleaseOwnedConsole(); }
                return 0;
            }
            System.Console.Error.WriteLine(reply.Error);
            return 1;
        }

        LaunchListenerState TryListen() => endpoint?.TryListen((request, peer, stop) => ReceiveLaunch(application, request, peer, stop))
            ?? LaunchListenerState.Unavailable;
    }

    private static int RunWindows(Application application, TerminalLaunch launch, TerminalSession? delegatedSession, ExtensionHost? scripts,
        Func<bool>? tryTakeOver)
    {
        if (OperatingSystem.IsMacOS()) { MacTerminalMenu.Configure(application); }
        var workspace = SessionWorkspace.FromLaunch(launch);
        bool eligible = delegatedSession is null && launch.Command is null && !launch.NewWindow &&
            launch.Title is null && launch.Profile.WorkingDirectory is null;
        var groups = workspace?.Open(eligible) ?? [];
        var windows = groups.Count == 0 ? [new TerminalWindow(application, launch.Profile, launch, delegatedSession, workspace)]
            : groups.Select(group => new TerminalWindow(application, launch.Profile, launch, delegatedSession, workspace, group)).ToArray();
        var terminal = windows[0];
        if (eligible) { SessionRecovery.Claim(windows); }
        if (tryTakeOver is not null)
        {
            var retry = new UITimer(terminal) { Interval = TimeSpan.FromSeconds(1) };
            retry.Tick += (_, _) =>
            {
                if (terminal.CanReceiveLaunch && tryTakeOver()) { retry.Stop(); }
                return default;
            };
            application.Dispatcher.Post(retry.Start);
        }
        QueueWindowStartup(application, windows);
        try
        {
            Func<bool>? keepAlive = scripts is null ? null : () => scripts.IsServing || TerminalExtensions.HasServices(application);
            var updates = ApplicationUpdates.Current;
            if (updates is not null) { updates.KeepsRunningWithoutWindows = keepAlive; }
            var result = application.RunIndependentWindows(windows, keepAlive is null ? null : () =>
            {
                bool staying = keepAlive();
                if (staying) { updates?.ContinueRunning(); }
                return staying;
            });
            if (result.IsSuccess) { return terminal.LaunchFailed ? 1 : 0; }
            System.Console.Error.WriteLine(result.Error.Message);
            return 1;
        }
        finally
        {
            TerminalExtensions.Retire(application);
            foreach (var window in windows) { window.Dispose(); }
            workspace?.ReapRetired();
        }
    }

    private static void QueueWindowStartup(Application application, TerminalWindow[] windows)
    {
        if (OperatingSystem.IsWindows() && WindowsLauncherConsole.HasReleaseOffer)
        {
            application.Dispatcher.Post(async () =>
            {
                // Native showing precedes this dispatch, but asynchronous initial shells can still refuse to start.
                await Task.WhenAll(windows.Select(window => window.InitialStartup));
                if (OperatingSystem.IsWindows() && !windows.Any(window => window.LaunchFailed))
                {
                    WindowsLauncherConsole.ReleaseOwnedConsole();
                }
            });
        }
        application.Dispatcher.Post(async () =>
        {
            foreach (var window in windows) { window.BeginSessionTracking(); }
            foreach (var window in windows) { await window.OfferRestoredElevation(); }
        });
    }

    internal static async Task<TerminalLaunchReply> ReceiveLaunch(Application application, TerminalLaunchRequest request,
        SafePipeHandle peer, CancellationToken stop)
    {
        if (request.Arguments is [ExtensionScriptCli.WireArgument] && request.Script is { } script)
            return await TerminalExtensions.ReceiveScriptAsync(application, script, stop).ConfigureAwait(false);

        if (request.Arguments is null || request.Arguments.Any(argument => argument is null) ||
            !Path.IsPathFullyQualified(request.Directory ?? string.Empty) ||
            (request.UserConfigPath is { } userConfig && !Path.IsPathFullyQualified(userConfig)))
        {
            return TerminalLaunchReply.Refused;
        }

        using var diagnostics = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        var launch = TerminalProfileLoader.ReadLaunch(request.Arguments, diagnostics, request.UserConfigPath, request.Directory);
        if (launch is null) { return new(true, diagnostics.ToString().TrimEnd()); }
        if (launch.NewWindow) { return TerminalLaunchReply.Refused; }
        launch = launch with { Startup = request.Startup ?? request.Delegation?.Startup };

        bool admitted = false;
        var reply = new TaskCompletionSource<TerminalLaunchReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { application.Dispatcher.Post(Deliver); }
        catch (InvalidOperationException) { return TerminalLaunchReply.Refused; }
        try { return await reply.Task.WaitAsync(stop).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            return Volatile.Read(ref admitted) ? new(true, "The receiving SoloTerm window closed during launch.")
                : TerminalLaunchReply.Refused;
        }

        async ValueTask Deliver()
        {
            var candidates = application.Hosts.Select(host => host.Window).OfType<TerminalWindow>()
                .Where(window => window.CanReceiveLaunch);
            var target = candidates.FirstOrDefault(window => window.IsActive) ?? candidates.FirstOrDefault();
            if (stop.IsCancellationRequested || target is null)
            {
                reply.TrySetResult(TerminalLaunchReply.Refused);
                return;
            }
            Volatile.Write(ref admitted, true);
            try
            {
                reply.TrySetResult(await DeliverToWindow());
            }
            catch (Exception failure) when (failure is InvalidOperationException or IOException or UnauthorizedAccessException or
                System.Runtime.InteropServices.ExternalException or OverflowException)
            {
                reply.TrySetResult(new(true, failure.Message));
            }

            async ValueTask<TerminalLaunchReply> DeliverToWindow()
            {
                if (request.Delegation is null)
                {
                    var outcome = await target.AdmitLaunch(launch, request.ActivationToken);
                    return new(true, outcome.Failure, ActivationError: outcome.ActivationError);
                }
                if (!OperatingSystem.IsWindows()) { return TerminalLaunchReply.Refused; }
                var accepted = await WindowsLaunchActivation.AcceptConsoleAsync(peer, request.Delegation);
                var delegated = await target.AdmitLaunch(launch with { Title = request.Delegation.Title }, null,
                    new TerminalSession(accepted.Host, tracksOriginalClient: true));
                return new(true, delegated.Failure, accepted.Input, accepted.Output, delegated.ActivationError);
            }
        }
    }
}
