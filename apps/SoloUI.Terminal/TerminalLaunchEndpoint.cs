using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Win32.SafeHandles;
using SoloUI.Terminal.Extensions;
using SoloUI.Terminal.Platform.MacOS;
using SoloUI.Terminal.Platform.Windows;

namespace SoloUI.Terminal;

internal sealed class TerminalLaunchEndpoint : IDisposable
{
    private const PipeOptions _options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private const int _maxPacket = 8 * 1024 * 1024;
    private const byte _acceptLaunch = 1;
    private static readonly byte[] _greeting = [_acceptLaunch];
    private readonly Mutex? _election;
    private SafeFileHandle? _macElection;
    private readonly string _pipeName;
    private readonly bool _waitForAcceptance;
    private readonly bool _instanceAddress;
    private readonly CancellationTokenSource _stop = new();
    private NamedPipeServerStream? _pipe;
    private Task? _listener;
    private int _serving;
    internal bool IsServing => Volatile.Read(ref _serving) != 0;

    internal TerminalLaunchEndpoint(string name, string? pipeName = null, bool waitForAcceptance = false)
        : this(pipeName ?? name, new Mutex(false, name, new NamedWaitHandleOptions
        {
            CurrentUserOnly = true,
            CurrentSessionOnly = OperatingSystem.IsWindows(),
        }), waitForAcceptance)
    {
    }

    private TerminalLaunchEndpoint(string pipeName, Mutex? election, bool waitForAcceptance, bool instanceAddress = false)
    {
        _pipeName = pipeName;
        _election = election;
        _waitForAcceptance = waitForAcceptance;
        _instanceAddress = instanceAddress;
    }

    internal static TerminalLaunchEndpoint? TryCreate()
    {
        var name = DesktopName();
        try
        {
            return OperatingSystem.IsMacOS() ? new(MacPipePath(name), election: null, waitForAcceptance: true) : new(name);
        }
        catch (Exception failure) when (EndpointUnavailable(failure)) { return null; }
    }

    internal static TerminalLaunchEndpoint CreateScriptHost(Guid instanceId)
    {
        var name = "soloterm-js-1-" + instanceId.ToString("N");
        return new(OperatingSystem.IsWindows() ? name : "/tmp/" + name,
            election: null, waitForAcceptance: true, instanceAddress: true);
    }

    internal static string ScriptDesktopScope() => ScopeName("soloterm-js-1-", DesktopScope(forLaunching: false));

    // The same absolute path and account-wide election are used from Finder and from separate shell sessions.
    internal static string MacPipePath(string name) => "/tmp/" + name;

    private static string DesktopName()
    {
        // The macOS greeting has its own name so both peers agree before any request bytes are sent.
        string prefix = OperatingSystem.IsMacOS() ? "soloterm-launch-mac-2-" :
            OperatingSystem.IsWindows() || OperatingSystem.IsLinux() ? "soloterm-launch-2-" : "soloterm-launch-1-";
        return ScopeName(prefix, DesktopScope(forLaunching: true));
    }

    private static string DesktopScope(bool forLaunching)
    {
        string scope;
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.GetCurrentProcess();
            using var identity = WindowsIdentity.GetCurrent();
            string release = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).ToUpperInvariant();
            // A shortcut to the current release must not hand its pane back to a retained predecessor.
            scope = $"{identity.User}:{identity.Owner}:{process.SessionId}:{(forLaunching ? release : "")}";
        }
        else if (OperatingSystem.IsMacOS())
        {
            // Keep an upgraded launch out of an older process that still owns live panes.
            scope = forLaunching ? $"{Environment.UserName}\n{typeof(Program).Assembly.GetName().Version}" : Environment.UserName;
        }
        else
        {
            scope = string.Join('\n', Environment.UserName, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
                Environment.GetEnvironmentVariable("XDG_SESSION_ID"), Environment.GetEnvironmentVariable("DISPLAY"),
                Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
            if (forLaunching && OperatingSystem.IsLinux())
            {
                scope += "\n" + Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            }
        }
        return scope;
    }

    private static string ScopeName(string prefix, string scope)
    {
        var id = SHA256.HashData(Encoding.UTF8.GetBytes(scope));
        return prefix + Convert.ToHexString(id.AsSpan(0, 16));
    }

    // Election covers bind through socket retirement, including recovery of a stale Unix socket.
    internal LaunchListenerState TryListen(
        Func<TerminalLaunchRequest, SafePipeHandle, CancellationToken, Task<TerminalLaunchReply>> handler, Action? idle = null)
    {
        if (_pipe is not null) { return LaunchListenerState.Listening; }
        try
        {
            if (!_instanceAddress)
            {
                if (OperatingSystem.IsMacOS())
                {
                    var state = MacLaunchElection.TryAcquire(_pipeName, out _macElection);
                    if (state != LaunchListenerState.Listening) { return state; }
                }
                else if (!_election!.WaitOne(0)) { return LaunchListenerState.Occupied; }
            }
        }
        catch (AbandonedMutexException) { }
        catch (Exception failure) when (EndpointUnavailable(failure)) { return LaunchListenerState.Unavailable; }

        try
        {
            _pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, _options);
            _listener = Task.Run(() => Listen(handler, idle));
            return LaunchListenerState.Listening;
        }
        catch (Exception failure) when (EndpointUnavailable(failure)) { return LaunchListenerState.Unavailable; }
        finally
        {
            if (_pipe is null) { ReleaseElection(); }
        }
    }

    private void ReleaseElection()
    {
        _macElection?.Dispose();
        _macElection = null;
        _election?.ReleaseMutex();
    }

    internal Task<TerminalLaunchReply> Forward(TerminalLaunchRequest request, CancellationToken cancellation) =>
        ForwardTo(_pipeName, request, connectMilliseconds: 3500, cancellation, _waitForAcceptance);

    internal Task<TerminalLaunchReply> ForwardScript(TerminalLaunchRequest request, int connectMilliseconds,
        CancellationToken cancellation) => ForwardTo(_pipeName, request, connectMilliseconds, cancellation, _waitForAcceptance);

    internal Task<TerminalLaunchReply> ForwardToRunningLinuxOwner(TerminalLaunchRequest request,
        CancellationToken cancellation) => ForwardTo(_pipeName, request, connectMilliseconds: 0, cancellation);

    private static async Task<TerminalLaunchReply> ForwardTo(string name, TerminalLaunchRequest request,
        int connectMilliseconds, CancellationToken cancellation, bool waitForAcceptance = false)
    {
        NamedPipeClientStream? client = null;
        try
        {
            client = new(".", name, PipeDirection.InOut, _options);
            await client.ConnectAsync(connectMilliseconds, cancellation).ConfigureAwait(false);
        }
        catch (Exception failure) when (EndpointUnavailable(failure) || failure is TimeoutException or OperationCanceledException)
        {
            client?.Dispose();
            return TerminalLaunchReply.Refused;
        }

        using var connected = client;
        if (OperatingSystem.IsWindows() && request.Script is null) { WindowsLaunchActivation.ShareForeground(connected.SafePipeHandle); }
        // A Unix connection may still be in the kernel backlog when the receiving window closes.
        bool payloadStarted = !waitForAcceptance;
        try
        {
            if (waitForAcceptance)
            {
                var greeting = new byte[1];
                await connected.ReadExactlyAsync(greeting, cancellation).ConfigureAwait(false);
                if (greeting[0] != _acceptLaunch) { return TerminalLaunchReply.Refused; }
            }
            var payload = JsonSerializer.SerializeToUtf8Bytes(request, LaunchPackets.Default.TerminalLaunchRequest);
            await WritePacketHeader(connected, payload.Length, cancellation).ConfigureAwait(false);
            // The receiver cannot dispatch with only a greeting and a length header.
            payloadStarted = true;
            await connected.WriteAsync(payload, cancellation).ConfigureAwait(false);
            return await ReadPacket(connected, LaunchPackets.Default.TerminalLaunchReply, cancellation).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or JsonException or SocketException or OperationCanceledException)
        {
            return !payloadStarted ? TerminalLaunchReply.Refused : request.Script is null
                ? new(true, "The existing SoloTerm instance did not confirm the launch.")
                : new(true, "The selected host did not confirm the script. It may have run.");
        }
    }

    private static bool EndpointUnavailable(Exception failure) =>
        failure is IOException or UnauthorizedAccessException or SocketException or WaitHandleCannotBeOpenedException ||
        !OperatingSystem.IsWindows() && failure is ArgumentOutOfRangeException;

    private async Task Listen(Func<TerminalLaunchRequest, SafePipeHandle, CancellationToken, Task<TerminalLaunchReply>> handler,
        Action? idle)
    {
        var pipe = _pipe!;
        var stop = _stop.Token;
        while (!stop.IsCancellationRequested)
        {
            bool connected = false;
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                connected = true;
                using var packetDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                packetDeadline.CancelAfter(TimeSpan.FromSeconds(4));
                if (_waitForAcceptance)
                {
                    await pipe.WriteAsync(_greeting, packetDeadline.Token).ConfigureAwait(false);
                }
                var request = await ReadPacket(pipe, LaunchPackets.Default.TerminalLaunchRequest, packetDeadline.Token)
                    .ConfigureAwait(false);
                Volatile.Write(ref _serving, 1);
                var reply = await handler(request, pipe.SafePipeHandle, stop).ConfigureAwait(false);
                using var replyDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await WritePacket(pipe, reply, LaunchPackets.Default.TerminalLaunchReply, replyDeadline.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is IOException or JsonException or UnauthorizedAccessException or
                OperationCanceledException)
            {
            }
            finally
            {
                try { if (connected) { pipe.Disconnect(); } }
                finally { if (Interlocked.Exchange(ref _serving, 0) != 0) idle?.Invoke(); }
            }
        }
    }

    internal static async Task<T> ReadPacket<T>(Stream stream, JsonTypeInfo<T> type, CancellationToken cancellation)
        where T : class
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, cancellation).ConfigureAwait(false);
        int bytes = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (bytes <= 0 || bytes > _maxPacket) { throw new IOException("Invalid SoloTerm launch packet length."); }
        var payload = new byte[bytes];
        await stream.ReadExactlyAsync(payload, cancellation).ConfigureAwait(false);
        return JsonSerializer.Deserialize(payload, type) ?? throw new IOException("Invalid SoloTerm launch packet.");
    }

    internal static async Task WritePacket<T>(Stream stream, T value, JsonTypeInfo<T> type, CancellationToken cancellation)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, type);
        await WritePacketHeader(stream, payload.Length, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellation).ConfigureAwait(false);
    }

    private static ValueTask WritePacketHeader(Stream stream, int length, CancellationToken cancellation)
    {
        if (length > _maxPacket) { throw new IOException("SoloTerm launch arguments are too large."); }
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, length);
        return stream.WriteAsync(header, cancellation);
    }

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The entry thread joins the cancelled listener after Application.Run.")]
    public void Dispose()
    {
        _stop.Cancel();
        if (_pipe is not null)
        {
            try { _listener!.GetAwaiter().GetResult(); }
            finally
            {
                _pipe.Dispose();
                ReleaseElection();
            }
        }
        _election?.Dispose();
        _stop.Dispose();
    }
}

internal enum LaunchListenerState { Unavailable, Occupied, Listening }

internal sealed record TerminalLaunchRequest(string[] Arguments, string Directory, string? ActivationToken,
    string? UserConfigPath, DelegatedConsole? Delegation = null, ExtensionScriptRequest? Script = null,
    WindowStartupIntent? Startup = null);

internal sealed record TerminalLaunchReply(bool Admitted, string? Error, long Input = 0, long Output = 0,
    string? ActivationError = null, string? ScriptResult = null)
{
    internal static TerminalLaunchReply Refused { get; } = new(false, null);
}

internal sealed record DelegatedConsole(long Signal, long Reference, long Server, long Client, string? Title,
    WindowStartupIntent? Startup = null);

[JsonSerializable(typeof(TerminalLaunchRequest))]
[JsonSerializable(typeof(TerminalLaunchReply))]
[JsonSerializable(typeof(ElevatedTabRequest))]
[JsonSerializable(typeof(ElevatedTabStart))]
internal sealed partial class LaunchPackets : JsonSerializerContext;

internal sealed record ElevatedTabRequest(Guid Tab, string Executable, string[] Arguments, string? Directory,
    int Columns, int Rows, bool PreferCompatibleReadLine = false);
internal sealed record ElevatedTabStart(int KeyboardFlagCeiling, string? Error);
