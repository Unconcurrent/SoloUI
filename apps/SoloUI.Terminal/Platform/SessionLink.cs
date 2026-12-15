using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json.Serialization;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal.Platform;

internal sealed record ShellRequest(TerminalCommand Command, string? Directory, int Columns, int Rows, string Recovery);
internal sealed record ShellReady(int Flags, bool Conpty, int Columns, int Rows, int Bytes, string? Error, TerminalModes Modes = default);

[JsonSerializable(typeof(ShellRequest))]
[JsonSerializable(typeof(ShellReady))]
internal sealed partial class ShellPackets : JsonSerializerContext;

// The UI owns this attachment. The process at the other end owns the terminal and the child.
internal sealed class SessionLink : ITerminalHost
{
    internal const string Argument = "--serve-terminal";
    internal const int Capacity = 4 * 1024 * 1024;
    internal const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _write = new(1);
    private readonly byte[] _header = new byte[8];
    private readonly TaskCompletionSource<int> _leader = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<int> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TerminalModes Modes { get; }
    internal bool Conpty { get; }
    public Stream Output { get; }
    public Task<int> LeaderExit { get; }
    public Task<int> Completion { get; }
    public int KeyboardFlagCeiling { get; }
    internal IReadOnlyList<TerminalRow>? History { get; private set; }

    internal void ForgetHistory() => History = null;

    private SessionLink(NamedPipeClientStream pipe, ShellReady ready)
    {
        LeaderExit = _leader.Task;
        Completion = _end.Task;
        _pipe = pipe;
        Output = new OutputStream(this);
        KeyboardFlagCeiling = ready.Flags;
        Conpty = ready.Conpty;
        Modes = ready.Modes;
    }

    internal static string PipeName(Guid id) => $"soloterm-{id:N}";

    internal static ProcessStartInfo HelperStart(string executable, string argument)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        }
        start.ArgumentList.Add(argument);
        return start;
    }

    internal static async ValueTask<SessionLink> ConnectAsync(Guid id, ShellRequest? request, CancellationToken stop,
        string? executable = null)
    {
        if (request is not null)
        {
            var start = HelperStart(executable ?? Environment.ProcessPath ?? throw new IOException("Missing SoloTerm path."), Argument);
            start.ArgumentList.Add(id.ToString("N"));
            using var child = Process.Start(start) ?? throw new IOException("The shell owner could not start.");
        }

        var pipe = new NamedPipeClientStream(".", PipeName(id), PipeDirection.InOut, Options);
        try
        {
            await pipe.ConnectAsync(request is null ? 2500 : 15000, stop).ConfigureAwait(false);
            if (request is not null)
            {
                await TerminalLaunchEndpoint.WritePacket(pipe, request, ShellPackets.Default.ShellRequest, stop).ConfigureAwait(false);
            }
            var ready = await TerminalLaunchEndpoint.ReadPacket(pipe, ShellPackets.Default.ShellReady, stop).ConfigureAwait(false);
            if (ready.Error is not null) { throw new IOException(ready.Error); }
            var link = new SessionLink(pipe, ready);
            if (ready.Bytes > 0)
            {
                if (ready.Bytes > Capacity) { throw new IOException("Invalid recovery window."); }
                byte[] history = new byte[ready.Bytes];
                await pipe.ReadExactlyAsync(history, stop).ConfigureAwait(false);
                // A detached parser has no clipboard, bell, transport, title or extension callbacks.
                var screen = new TerminalScreen(ready.Columns, ready.Rows);
                new TerminalParser(screen).Feed(history);
                link.History = screen.RetainedPrimaryNewestFirst().ToArray();
            }
            return link;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellation)
    {
        while (!data.IsEmpty)
        {
            int length = Math.Min(data.Length, 65536);
            await WriteAsync(length, 0, data[..length], cancellation).ConfigureAwait(false);
            data = data[length..];
        }
    }

    public ValueTask ResizeAsync(int columns, int rows, CancellationToken cancellation) =>
        WriteAsync(-columns, rows, default, cancellation);

    private async ValueTask WriteAsync(int kind, int value, ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        await _write.WaitAsync(token).ConfigureAwait(false);
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(_header, kind);
            BinaryPrimitives.WriteInt32LittleEndian(_header.AsSpan(4), value);
            await _pipe.WriteAsync(_header, token).ConfigureAwait(false);
            if (!bytes.IsEmpty) { await _pipe.WriteAsync(bytes, token).ConfigureAwait(false); }
        }
        finally { _write.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await WriteAsync(0, 0, default, stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { _pipe.Dispose(); }
    }

    private sealed class OutputStream(SessionLink owner) : Stream
    {
        private readonly byte[] _header = new byte[8];
        private int _remaining;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (owner.Completion.IsCompleted || buffer.IsEmpty) { return 0; }
            try
            {
                while (_remaining == 0)
                {
                    await owner._pipe.ReadExactlyAsync(_header, cancellationToken).ConfigureAwait(false);
                    int length = BinaryPrimitives.ReadInt32LittleEndian(_header);
                    int code = BinaryPrimitives.ReadInt32LittleEndian(_header.AsSpan(4));
                    if (length <= 0)
                    {
                        owner._leader.TrySetResult(code);
                        if (length == 0) { owner._end.TrySetResult(code); return 0; }
                    }
                    else { _remaining = length; }
                }
                int read = await owner._pipe.ReadAsync(buffer[..Math.Min(_remaining, buffer.Length)], cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0) { throw new EndOfStreamException(); }
                _remaining -= read;
                return read;
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                owner._leader.TrySetCanceled(cancellationToken);
                owner._end.TrySetCanceled(cancellationToken);
                throw;
            }
        }

        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { owner._pipe.Dispose(); }
            base.Dispose(disposing);
        }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
