using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.Windows;

internal sealed partial class WindowsTerminalHost : ITerminalHost
{
    private const uint _startUseStandardHandles = 0x100;
    private const uint _duplicateSameAccess = 2;
    private const uint _waitFailed = uint.MaxValue;
    private const int _notImplemented = unchecked((int)0x80004001);
    private static readonly byte[] _literalFocusIn =
        "\u001b[0;0;27;1;0;1_\u001b[0;0;91;1;0;1_\u001b[0;0;73;1;0;1_"u8.ToArray();
    private static readonly byte[] _literalFocusOut =
        "\u001b[0;0;27;1;0;1_\u001b[0;0;91;1;0;1_\u001b[0;0;79;1;0;1_"u8.ToArray();
    private readonly ProcessSignal _process;
    private readonly ProcessSignal? _consoleServer;
    private EventWaitHandle? _delegatedConsoleAllocation;
    private bool _releasedLauncherConsole;
    private readonly Stream _input;
    private readonly object _lifetime = new();
    private readonly bool _ownsClient;
    private readonly TaskCompletionSource<int> _leaderExit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private nint _console;
    private bool _resizeUnavailable;

    private WindowsTerminalHost(nint console, SafeFileHandle input, SafeFileHandle output, SafeWaitHandle process,
        int keyboardFlagCeiling, bool ownsClient, SafeWaitHandle? consoleServer = null)
    {
        _console = console;
        var inputStream = new FileStream(input, FileAccess.Write);
        try { Output = new FileStream(output, FileAccess.Read); }
        catch
        {
            inputStream.Dispose();
            throw;
        }
        _input = inputStream;
        _ownsClient = ownsClient;
        KeyboardFlagCeiling = keyboardFlagCeiling;
        _process = new ProcessSignal(process);
        _consoleServer = consoleServer is null ? null : new ProcessSignal(consoleServer);
        if (OperatingSystem.IsWindows() && !ownsClient)
        {
            _delegatedConsoleAllocation = WindowsLauncherConsole.RegisterDelegatedConsole(process);
        }
        LeaderExit = _leaderExit.Task;
        Completion = Task.Run(Wait);
    }

    internal static WindowsTerminalHost Start(int columns, int rows, string? executable = null,
        IReadOnlyList<string>? arguments = null, string? directory = null, bool preferCompatibleReadLine = false)
    {
        Require(CreatePipe(out var readInput, out var writeInput, 0, 0), "Create console input pipe");
        using (readInput)
        {
            SafeFileHandle? readOutput = null;
            nint console = 0;
            SafeWaitHandle? process = null;
            bool transferred = false;
            try
            {
                Require(CreatePipe(out readOutput, out var writeOutput, 0, 0), "Create console output pipe");
                int keyboardFlagCeiling;
                using (writeOutput)
                {
                    int result = WindowsPseudoConsole.Create(Size(columns, rows), readInput, writeOutput, out console,
                        out keyboardFlagCeiling);
                    if (result < 0) { Marshal.ThrowExceptionForHR(result); }
                }
                var shell = executable ?? Environment.GetEnvironmentVariable("COMSPEC") ??
                    Path.Combine(Environment.SystemDirectory, "cmd.exe");
                string target = ResolveExecutable(shell, directory);
                string? environment = preferCompatibleReadLine ? PowerShellEnvironment(target) : null;
                process = new SafeWaitHandle(Spawn(console, target, arguments ?? [], directory, environment), ownsHandle: true);
                Marshal.ThrowExceptionForHR(WindowsPseudoConsole.Release(console));
                var host = new WindowsTerminalHost(console, writeInput, readOutput, process, keyboardFlagCeiling, ownsClient: true);
                transferred = true;
                return host;
            }
            finally
            {
                if (!transferred)
                {
                    writeInput.Dispose();
                    readOutput?.Dispose();
                    if (process is not null)
                    {
                        _ = TerminateProcess(process, 1);
                        process.Dispose();
                    }
                    if (console != 0) { WindowsPseudoConsole.Close(console); }
                }
            }
        }
    }

    internal static WindowsTerminalHost Accept(nint signal, nint reference, nint server, nint client,
        out nint input, out nint output)
    {
        Require(CreatePipe(out var readInput, out var writeInput, 0, 0), "Create delegated console input pipe");
        using (readInput)
        using (writeInput)
        {
            Require(CreatePipe(out var readOutput, out var writeOutput, 0, 0), "Create delegated console output pipe");
            using (readOutput)
            using (writeOutput)
            {
                var host = Attach(writeInput.DangerousGetHandle(), readOutput.DangerousGetHandle(), signal, reference, server, client);
                input = readInput.DangerousGetHandle();
                output = writeOutput.DangerousGetHandle();
                readInput.SetHandleAsInvalid();
                writeOutput.SetHandleAsInvalid();
                return host;
            }
        }
    }

    // The caller retains every borrowed handle, including on refusal. Pack takes ownership of three duplicates.
    internal static WindowsTerminalHost Attach(nint input, nint output, nint signal, nint reference, nint server, nint client)
    {
        using var ownedServer = new SafeFileHandle(Duplicate(server), ownsHandle: true);
        using var ownedReference = new SafeFileHandle(Duplicate(reference), ownsHandle: true);
        using var ownedSignal = new SafeFileHandle(Duplicate(signal), ownsHandle: true);
        var ownedClient = new SafeWaitHandle(Duplicate(client), ownsHandle: true);
        SafeWaitHandle? serverLifetime = null;
        SafeFileHandle? ownedInput = null, ownedOutput = null;
        nint console = 0;
        bool transferred = false;
        try
        {
            Require(GetExitCodeProcess(ownedClient, out _), "Read delegated console client status");
            Require(WaitForSingleObject(ownedClient, 0) != _waitFailed ? 1 : 0, "Wait for delegated console client");
            serverLifetime = new SafeWaitHandle(Duplicate(server), ownsHandle: true);
            Require(WaitForSingleObject(serverLifetime, 0) != _waitFailed ? 1 : 0, "Wait for delegated console server");
            ownedInput = new SafeFileHandle(Duplicate(input), ownsHandle: true);
            ownedOutput = new SafeFileHandle(Duplicate(output), ownsHandle: true);

            Marshal.ThrowExceptionForHR(WindowsPseudoConsole.Pack(ownedServer.DangerousGetHandle(),
                ownedReference.DangerousGetHandle(), ownedSignal.DangerousGetHandle(), out console));
            ownedServer.SetHandleAsInvalid();
            ownedReference.SetHandleAsInvalid();
            ownedSignal.SetHandleAsInvalid();
            Marshal.ThrowExceptionForHR(WindowsPseudoConsole.Release(console));

            var host = new WindowsTerminalHost(console, ownedInput, ownedOutput, ownedClient,
                keyboardFlagCeiling: 0, ownsClient: false, serverLifetime);
            transferred = true;
            return host;
        }
        finally
        {
            if (!transferred)
            {
                ownedInput?.Dispose();
                ownedOutput?.Dispose();
                ownedClient.Dispose();
                serverLifetime?.Dispose();
                if (console != 0) { WindowsPseudoConsole.Close(console); }
            }
        }
    }

    private static nint Duplicate(nint source)
    {
        // The current-process pseudohandle also denotes the destination process.
        if (source == 0 || source == -1) { throw new ArgumentException("A delegated console handle must be valid.", nameof(source)); }
        nint current = -1;
        Require(DuplicateHandle(current, source, current, out nint duplicate, 0, 0, _duplicateSameAccess),
            "Duplicate delegated console handle");
        return duplicate;
    }

    private static string ResolveExecutable(string executable, string? directory)
    {
        string workingDirectory = directory ?? Environment.CurrentDirectory;
        if (Path.GetFileName(executable) != executable)
        {
            return Path.GetFullPath(executable, workingDirectory);
        }

        string name = Path.HasExtension(executable) ? executable : executable + ".exe";
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (path is not null)
        {
            foreach (string entry in path.Split(Path.PathSeparator))
            {
                string folder = entry.Trim('"');
                string candidate = Path.GetFullPath(Path.Combine(folder, name), workingDirectory);
                if (File.Exists(candidate)) { return candidate; }
            }
        }
        throw new FileNotFoundException($"Executable '{executable}' was not found on PATH.", executable);
    }

    public Stream Output { get; }
    public Task<int> Completion { get; }
    public Task<int> LeaderExit { get; }
    public int KeyboardFlagCeiling { get; }
    internal bool UsesConptyFocusProtocol => _ownsClient && WindowsPseudoConsole.UsesAppLocalConsole;
    internal bool ReleasedLauncherConsole
    {
        get
        {
            lock (_lifetime) { return _releasedLauncherConsole || _delegatedConsoleAllocation?.WaitOne(0) == true; }
        }
    }

    private int Wait()
    {
        try
        {
            // The released ConPTY reference lets the server exit when its last client detaches.
            _ = (_consoleServer ?? _process).WaitOne();
            int result = _consoleServer is null ? ReadExitCode(_process.SafeWaitHandle) : ReadDelegatedExitCode(_process.SafeWaitHandle);
            _leaderExit.TrySetResult(result);
            return result;
        }
        catch (Win32Exception failure)
        {
            var error = new IOException("Could not observe the original console client exit.", failure);
            _leaderExit.TrySetException(error);
            throw error;
        }
        finally { CloseConsole(); }
    }

    internal static int ReadDelegatedExitCode(SafeWaitHandle process)
    {
        // An attached client can detach without exiting. Only a signaled process has a final exit code.
        uint state = WaitForSingleObject(process, 0);
        Require(state != _waitFailed ? 1 : 0, "Check delegated console client exit");
        return state == 0 ? ReadExitCode(process) : 0;
    }

    private static int ReadExitCode(SafeWaitHandle process)
    {
        Require(GetExitCodeProcess(process, out int result), "Read shell exit status");
        return result;
    }

    private void CloseConsole()
    {
        nint handle;
        lock (_lifetime)
        {
            handle = _console;
            _console = 0;
        }
        if (handle != 0) { WindowsPseudoConsole.Close(handle); }
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellation)
    {
        await _input.WriteAsync(data, cancellation).ConfigureAwait(false);
        await _input.FlushAsync(cancellation).ConfigureAwait(false);
    }

    internal ReadOnlyMemory<byte> EncodeRestoredFocus(bool focused, ReadOnlyMemory<byte> report)
    {
        if (!UsesConptyFocusProtocol) { return report; }

        // ConPTY consumes standard focus packets while its own mode is reset. The Win32 input
        // encoding passes the restored report as literal VT text to the client.
        return LiteralFocus(focused);
    }

    internal static ReadOnlyMemory<byte> LiteralFocus(bool focused) => focused ? _literalFocusIn : _literalFocusOut;

    public ValueTask ResizeAsync(int columns, int rows, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        lock (_lifetime)
        {
            if (_console == 0 || _resizeUnavailable) { return ValueTask.CompletedTask; }
            int result = WindowsPseudoConsole.Resize(_console, Size(columns, rows));
            if (result == _notImplemented && WindowsPseudoConsole.UsesWineConsole)
            {
                // This Wine console retains its initial size and still accepts the same input stream.
                _resizeUnavailable = true;
                return ValueTask.CompletedTask;
            }
            if (result < 0) { Marshal.ThrowExceptionForHR(result); }
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => new(Task.Run(CloseAsync));

    private async Task CloseAsync()
    {
        try
        {
            await _input.DisposeAsync().ConfigureAwait(false);
            if (_ownsClient && !_process.WaitOne(0)) { _ = TerminateProcess(_process.SafeWaitHandle, 1); }
            CloseConsole();
            try { _ = await Completion.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
            catch (IOException) { }
        }
        finally
        {
            await Output.DisposeAsync().ConfigureAwait(false);
            _consoleServer?.Dispose();
            lock (_lifetime)
            {
                _releasedLauncherConsole |= _delegatedConsoleAllocation?.WaitOne(0) == true;
                _delegatedConsoleAllocation?.Dispose();
                _delegatedConsoleAllocation = null;
            }
            _process.Dispose();
        }
    }

    private static WindowsPseudoConsole.Coord Size(int columns, int rows) => new(checked((short)columns), checked((short)rows));

    private static unsafe nint Spawn(nint console, string executable, IReadOnlyList<string> arguments,
        string? directory, string? environment)
    {
        nuint bytes = 0;
        _ = InitializeProcThreadAttributeList(0, 1, 0, ref bytes);
        nint list = (nint)NativeMemory.Alloc(bytes);
        try
        {
            Require(InitializeProcThreadAttributeList(list, 1, 0, ref bytes), "Initialize console attributes");
            try { return SpawnWithAttributes(console, list, executable, arguments, directory, environment); }
            finally { DeleteProcThreadAttributeList(list); }
        }
        finally { NativeMemory.Free((void*)list); }
    }

    private static unsafe nint SpawnWithAttributes(nint console, nint list, string executable, IReadOnlyList<string> arguments,
        string? directory, string? environment)
    {
        Require(UpdateProcThreadAttribute(list, 0, 0x20016, console, (nuint)IntPtr.Size, 0, 0), "Attach console attributes");
        // Empty standard handles let the pseudoconsole supply its own streams even under a redirected parent.
        var startup = new StartupEx
        {
            Info = new StartupInfo { Size = sizeof(StartupEx), Flags = _startUseStandardHandles },
            Attributes = list,
        };
        var command = MakeCommandLine(executable, arguments);
        fixed (char* text = command)
        fixed (char* block = environment)
        {
            const uint extendedStartup = 0x80000;
            const uint unicodeEnvironment = 0x400;
            Require(CreateProcess(executable, text, 0, 0, 0, extendedStartup | unicodeEnvironment, (nint)block,
                directory, ref startup, out var process), "Start console shell");
            _ = CloseHandle(process.Thread);
            return process.Process;
        }
    }

    private static char[] MakeCommandLine(string executable, IReadOnlyList<string> arguments)
    {
        var command = new StringBuilder();
        Quote(command, executable);
        foreach (string argument in arguments)
        {
            _ = command.Append(' ');
            Quote(command, argument);
        }
        _ = command.Append((char)0);
        return command.ToString().ToCharArray();
    }

    private static void Quote(StringBuilder command, string value)
    {
        if (value.Length > 0 && value.AsSpan().IndexOfAny(' ', '\t', '"') < 0)
        {
            _ = command.Append(value);
            return;
        }
        const char Slash = (char)92;
        _ = command.Append('"');
        int escapes = 0;
        foreach (char c in value)
        {
            if (c == Slash) { escapes++; continue; }
            _ = command.Append(Slash, c == '"' ? escapes * 2 + 1 : escapes).Append(c);
            escapes = 0;
        }
        _ = command.Append(Slash, escapes * 2).Append('"');
    }

    private static void Require(int result, string operation)
    {
        if (result == 0) { throw new Win32Exception(Marshal.GetLastPInvokeError(), operation); }
    }

    private sealed class ProcessSignal : WaitHandle
    {
        internal ProcessSignal(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        internal int Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, XSize, YSize, XCount, YCount, Fill, Flags;
        internal ushort Show, ReservedLength;
        internal nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupEx { internal StartupInfo Info; internal nint Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { internal nint Process, Thread; internal int ProcessId, ThreadId; }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int DuplicateHandle(nint sourceProcess, nint source, nint targetProcess, out nint target,
        uint access, int inherit, uint options);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CreatePipe(out SafeFileHandle read, out SafeFileHandle write, nint attributes, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int InitializeProcThreadAttributeList(nint list, int count, int flags, ref nuint bytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int UpdateProcThreadAttribute(nint list, uint flags, nuint key, nint value, nuint bytes, nint old,
        nint received);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static unsafe partial int CreateProcess(string executable, char* command, nint processAttributes, nint threadAttributes,
        int inherit, uint flags, nint environment, string? cwd, ref StartupEx startup, out ProcessInfo process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetExitCodeProcess(SafeWaitHandle process, out int code);

    [LibraryImport("kernel32.dll")]
    private static partial int TerminateProcess(SafeWaitHandle process, uint code);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
