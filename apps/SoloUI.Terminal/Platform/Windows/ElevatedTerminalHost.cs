using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace SoloUI.Terminal.Platform.Windows;

internal sealed class ElevatedTerminalHost : ITerminalHost
{
    private const byte _input = 1;
    private const byte _resize = 2;
    private const int _maximumInput = 65536;
    private const byte _drained = 1;
    private readonly PipeStream _commands;
    private readonly TaskCompletionSource<int> _leaderExit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal ElevatedTerminalHost(PipeStream commands, PipeStream output, int keyboardFlagCeiling)
    {
        _commands = commands;
        Output = output;
        KeyboardFlagCeiling = keyboardFlagCeiling;
        LeaderExit = _leaderExit.Task;
        Completion = ReadLifecycleAsync();
    }

    public Stream Output { get; }
    public int KeyboardFlagCeiling { get; }
    public Task<int> LeaderExit { get; }
    public Task<int> Completion { get; }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellation)
    {
        var header = new byte[5];
        header[0] = _input;
        while (!data.IsEmpty)
        {
            int length = Math.Min(data.Length, _maximumInput);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), length);
            await _commands.WriteAsync(header, cancellation).ConfigureAwait(false);
            await _commands.WriteAsync(data[..length], cancellation).ConfigureAwait(false);
            data = data[length..];
        }
    }

    public ValueTask ResizeAsync(int columns, int rows, CancellationToken cancellation)
    {
        var header = new byte[5];
        header[0] = _resize;
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(1), checked((short)columns));
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(3), checked((short)rows));
        return _commands.WriteAsync(header, cancellation);
    }

    [SuppressMessage("Usage", "VSTHRD003", Justification = "Closing the command pipe settles its independent exit read.")]
    public async ValueTask DisposeAsync()
    {
        await _commands.DisposeAsync().ConfigureAwait(false);
        await Output.DisposeAsync().ConfigureAwait(false);
        await FinishAsync(Completion).ConfigureAwait(false);
    }

    private async Task<int> ReadLifecycleAsync()
    {
        var exit = new byte[sizeof(int)];
        try
        {
            await _commands.ReadExactlyAsync(exit).ConfigureAwait(false);
            int code = BinaryPrimitives.ReadInt32LittleEndian(exit);
            _leaderExit.TrySetResult(code);
            await _commands.ReadExactlyAsync(exit.AsMemory(0, 1)).ConfigureAwait(false);
            if (exit[0] != _drained) { throw new IOException("The elevated terminal did not report its output drain."); }
            return code;
        }
        catch (IOException failure)
        {
            _leaderExit.TrySetException(failure);
            throw;
        }
        catch (ObjectDisposedException)
        {
            _leaderExit.TrySetCanceled();
            throw;
        }
    }

    internal static async Task RunTabAsync(string root, ElevatedTabRequest request, uint owner, uint session,
        CancellationToken cancellation)
    {
        var name = TabName(root, request.Tab);
        using var commands = await WindowsElevationPipe.ConnectAsync(name, PipeDirection.InOut, owner, session,
            cancellation).ConfigureAwait(false);
        using var output = await WindowsElevationPipe.ConnectAsync(name + "-o", PipeDirection.Out, owner, session,
            cancellation).ConfigureAwait(false);
        WindowsTerminalHost host;
        try
        {
            host = WindowsTerminalHost.Start(request.Columns, request.Rows, request.Executable,
                request.Arguments, request.Directory, request.PreferCompatibleReadLine);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ExternalException or ArgumentException)
        {
            await TerminalLaunchEndpoint.WritePacket(commands, new ElevatedTabStart(0, failure.Message),
                LaunchPackets.Default.ElevatedTabStart, cancellation).ConfigureAwait(false);
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task? receive = null;
        Task? send = null;
        try
        {
            await TerminalLaunchEndpoint.WritePacket(commands, new ElevatedTabStart(host.KeyboardFlagCeiling, null),
                LaunchPackets.Default.ElevatedTabStart, cancellation).ConfigureAwait(false);
            receive = ReceiveAsync(host, commands, stop.Token);
            send = host.Output.CopyToAsync(output, stop.Token);
            var first = await Task.WhenAny(receive, send, host.LeaderExit).ConfigureAwait(false);
            if (first == receive) { return; }
            if (first == send) { await send.ConfigureAwait(false); }
            int code = await host.LeaderExit.ConfigureAwait(false);
            var exit = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(exit, code);
            await commands.WriteAsync(exit, cancellation).ConfigureAwait(false);
            await send.ConfigureAwait(false);
            _ = await host.Completion.ConfigureAwait(false);
            exit[0] = _drained;
            await commands.WriteAsync(exit.AsMemory(0, 1), cancellation).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await host.DisposeAsync().ConfigureAwait(false);
            if (receive is not null) { await FinishAsync(receive).ConfigureAwait(false); }
            if (send is not null) { await FinishAsync(send).ConfigureAwait(false); }
        }
    }

    private static async Task ReceiveAsync(WindowsTerminalHost host, Stream commands, CancellationToken cancellation)
    {
        var header = new byte[5];
        var buffer = new byte[_maximumInput];
        while (true)
        {
            await commands.ReadExactlyAsync(header, cancellation).ConfigureAwait(false);
            if (header[0] == _resize)
            {
                short columns = BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(1));
                short rows = BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(3));
                if (columns <= 0 || rows <= 0) { throw new IOException("Invalid elevated terminal size."); }
                await host.ResizeAsync(columns, rows, cancellation).ConfigureAwait(false);
                continue;
            }

            int size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
            if (header[0] != _input || size <= 0 || size > buffer.Length) { throw new IOException("Invalid elevated terminal input."); }
            await commands.ReadExactlyAsync(buffer.AsMemory(0, size), cancellation).ConfigureAwait(false);
            await host.SendAsync(buffer.AsMemory(0, size), cancellation).ConfigureAwait(false);
        }
    }

    internal static string TabName(string root, Guid tab) => $"{root}-{tab:N}";

    [SuppressMessage("Usage", "VSTHRD003", Justification = "These transport tasks run independent of the dispatcher.")]
    internal static async Task FinishAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception failure) when (failure is IOException or OperationCanceledException or ObjectDisposedException or
            UnauthorizedAccessException or Win32Exception or TimeoutException)
        {
        }
    }
}
