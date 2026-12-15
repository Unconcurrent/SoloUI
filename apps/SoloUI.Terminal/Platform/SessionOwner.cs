using System.Buffers.Binary;
using System.IO.Pipes;
using SoloUI.Controls.Terminal;
using SoloUI.Terminal.Platform.Windows;

namespace SoloUI.Terminal.Platform;

// One owner per shell. A broken attachment detaches. Only an explicit close or child exit ends ownership.
internal sealed class SessionOwner(Guid id, ITerminalHost host, ShellRequest request)
{
    private readonly byte[] _read = new byte[16384];
    private readonly byte[] _header = new byte[8];
    private byte[] _history = new byte[16384];
    private readonly TerminalParser _modes = new(new TerminalScreen(2, 2), host.KeyboardFlagCeiling);
    private int _cursor;
    private int _length;
    private int _columns = request.Columns;
    private int _rows = request.Rows;
    private Task<int>? _pending;
    private bool _close;
    private string Marker => Path.Combine(request.Recovery, id.ToString("N"));

    private static NamedPipeServerStream Listen(Guid key) =>
        new(SessionLink.PipeName(key), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, SessionLink.Options);

    internal static async Task<int> RunAsync(Guid key)
    {
        try
        {
            using var first = Listen(key);
            using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await first.WaitForConnectionAsync(startup.Token).ConfigureAwait(false);
            var options = await TerminalLaunchEndpoint.ReadPacket(first, ShellPackets.Default.ShellRequest, startup.Token)
                .ConfigureAwait(false);
            ITerminalHost shell;
            try
            {
                shell = await TerminalSession.OpenAsync(options.Command, options.Directory, options.Columns, options.Rows, startup.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                await TerminalLaunchEndpoint.WritePacket(first, new ShellReady(0, false, 0, 0, 0, error.Message),
                    ShellPackets.Default.ShellReady, startup.Token).ConfigureAwait(false);
                return 1;
            }

            await using (shell.ConfigureAwait(false))
            {
                var owner = new SessionOwner(key, shell, options);
                owner._modes.ConfigureConptyFocusProtocol(shell is WindowsTerminalHost { UsesConptyFocusProtocol: true });
                try { await owner.ServeAsync(first).ConfigureAwait(false); }
                finally
                {
                    if (File.Exists(owner.Marker)) { File.Delete(owner.Marker); }
                }
            }
            return 0;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    private async Task ServeAsync(NamedPipeServerStream first)
    {
        await AttachAsync(first).ConfigureAwait(false);
        await first.DisposeAsync().ConfigureAwait(false);
        while (!_close)
        {
            using var pipe = Listen(id);
            Directory.CreateDirectory(request.Recovery);
            using (File.Create(Marker)) { }
            var connection = pipe.WaitForConnectionAsync();
            while (!connection.IsCompleted)
            {
                var read = ReadAsync();
                if (await Task.WhenAny(connection, read).ConfigureAwait(false) == connection) { break; }
                if (await CaptureAsync().ConfigureAwait(false) == 0) { return; }
            }
            await connection.ConfigureAwait(false);
            File.Delete(Marker);
            await AttachAsync(pipe).ConfigureAwait(false);
        }
    }

    private Task<int> ReadAsync() => _pending ??= host.Output.ReadAsync(_read.AsMemory()).AsTask();

    private async Task<int> CaptureAsync()
    {
        int count = await ReadAsync().ConfigureAwait(false);
        _pending = null;
        _modes.TrackModes(_read.AsSpan(0, count));
        if (_length + count > _history.Length && _history.Length < SessionLink.Capacity)
        {
            Array.Resize(ref _history, Math.Min(SessionLink.Capacity, _history.Length * 2));
            _cursor = _length;
        }
        int split = Math.Min(count, _history.Length - _cursor);
        _read.AsSpan(0, split).CopyTo(_history.AsSpan(_cursor));
        _read.AsSpan(split, count - split).CopyTo(_history);
        _cursor = (_cursor + count) % _history.Length;
        _length = Math.Min(_length + count, _history.Length);
        return count;
    }

    private async Task AttachAsync(NamedPipeServerStream pipe)
    {
        using var stop = new CancellationTokenSource();
        Task? commands = null;
        try
        {
            var ready = new ShellReady(host.KeyboardFlagCeiling, host is WindowsTerminalHost { UsesConptyFocusProtocol: true },
                _columns, _rows, _length, null, _modes.Modes);
            await TerminalLaunchEndpoint.WritePacket(pipe, ready, ShellPackets.Default.ShellReady, stop.Token).ConfigureAwait(false);
            int start = _cursor;
            var bytes = _history.AsMemory(0, _length);
            await pipe.WriteAsync(bytes[start..], stop.Token).ConfigureAwait(false);
            await pipe.WriteAsync(bytes[..start], stop.Token).ConfigureAwait(false);
            commands = CommandsAsync(pipe, stop.Token);
            bool leaderSent = false;
            var leader = host.LeaderExit.WaitAsync(stop.Token);
            while (!commands.IsCompleted)
            {
                var read = ReadAsync();
                var next = leaderSent ? await Task.WhenAny(commands, read).ConfigureAwait(false)
                    : await Task.WhenAny(commands, read, leader).ConfigureAwait(false);
                if (next == commands) { break; }
                if (next == leader)
                {
                    await HeaderAsync(pipe, -1, await leader.ConfigureAwait(false)).ConfigureAwait(false);
                    leaderSent = true;
                    continue;
                }
                int count = await CaptureAsync().ConfigureAwait(false);
                if (count == 0)
                {
                    _close = true;
                    await HeaderAsync(pipe, 0, await host.Completion.WaitAsync(stop.Token).ConfigureAwait(false)).ConfigureAwait(false);
                    return;
                }
                await HeaderAsync(pipe, count, 0).ConfigureAwait(false);
                await pipe.WriteAsync(_read.AsMemory(0, count), stop.Token).ConfigureAwait(false);
            }
            await commands.ConfigureAwait(false);
        }
        catch (IOException) when (!_close) { }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (commands is not null) { await commands.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
        }
    }

    private ValueTask HeaderAsync(Stream pipe, int size, int code)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_header, size);
        BinaryPrimitives.WriteInt32LittleEndian(_header.AsSpan(4), code);
        return pipe.WriteAsync(_header);
    }

    private async Task CommandsAsync(Stream pipe, CancellationToken token)
    {
        byte[] input = new byte[65536];
        while (true)
        {
            await pipe.ReadExactlyAsync(input.AsMemory(0, 8), token).ConfigureAwait(false);
            int kind = BinaryPrimitives.ReadInt32LittleEndian(input);
            int rows = BinaryPrimitives.ReadInt32LittleEndian(input.AsSpan(4));
            if (kind == 0) { _close = true; return; }
            if (kind < 0)
            {
                await host.ResizeAsync(-kind, rows, token).ConfigureAwait(false);
                _columns = -kind;
                _rows = rows;
            }
            else
            {
                if (kind > input.Length) { throw new IOException("Invalid terminal input size."); }
                await pipe.ReadExactlyAsync(input.AsMemory(0, kind), token).ConfigureAwait(false);
                await host.SendAsync(input.AsMemory(0, kind), token).ConfigureAwait(false);
            }
        }
    }
}
