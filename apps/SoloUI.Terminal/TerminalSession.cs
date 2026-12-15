using System.Runtime.InteropServices;
using System.Threading.Channels;
using SoloUI.Controls.Terminal;
using SoloUI.Terminal.Platform;
using SoloUI.Terminal.Platform.Unix;
using SoloUI.Terminal.Platform.Windows;

namespace SoloUI.Terminal;

internal sealed partial class TerminalSession : ITerminalTransport, IRestoredTerminalFocusTransport, IAsyncDisposable
{
    private readonly ITerminalHost _host;
    private readonly Channel<Request> _requests = Channel.CreateBounded<Request>(256);
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource<IOException> _writeFailure = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _writer;
    private Task _reader = Task.CompletedTask;
    private volatile bool _closed;
    private volatile bool _leaderEnded;
    private int _leaderExitCode;
    private readonly bool _retireWithConsole;

    internal bool TracksOriginalClient { get; }
    internal bool RetireWithConsole
    {
        get => _retireWithConsole || _host is WindowsTerminalHost { ReleasedLauncherConsole: true };
        init => _retireWithConsole = value;
    }
    internal bool UsesConptyResizeOrigin => OperatingSystem.IsWindows() &&
        _host is WindowsTerminalHost or ElevatedTerminalHost or SessionLink;
    internal int KeyboardFlagCeiling => _host.KeyboardFlagCeiling;
    internal int? KnownLeaderExitCode => _leaderEnded ? _leaderExitCode : null;
    internal bool CanAcceptInput => !_closed && !_host.LeaderExit.IsCompletedSuccessfully;

    internal static async ValueTask<TerminalSession> StartAsync(TerminalCommand command, string? directory,
        int columns, int rows, CancellationToken cancellation)
    {
        return new TerminalSession(await OpenAsync(command, directory, columns, rows, cancellation));
    }

    internal static async ValueTask<ITerminalHost> OpenAsync(TerminalCommand command, string? directory,
        int columns, int rows, CancellationToken cancellation) =>
        OperatingSystem.IsWindows()
            ? WindowsTerminalHost.Start(columns, rows, command.Executable, command.Arguments, directory, command.PreferCompatibleReadLine)
            : await UnixTerminalHost.StartAsync(columns, rows, command.Executable, command.Arguments, directory, cancellation);

    internal TerminalSession(ITerminalHost host, bool tracksOriginalClient = false)
    {
        _host = host;
        TracksOriginalClient = tracksOriginalClient;
        _writer = Task.Run(WriteAsync);
    }

    internal void StartReading(Application application, TerminalControl terminal,
        Action<TerminalSession, IOException> failed, Action<TerminalSession, int> exited,
        Action<TerminalSession>? leaderExited = null) =>
        _reader = Task.Run(() => ReadAsync(application, terminal, failed, exited, leaderExited));

    public ValueTask SendAsync(ReadOnlyMemory<byte> bytes) => Enqueue(new Request(bytes, 0, 0));

    bool IRestoredTerminalFocusTransport.UsesConptyFocusProtocol =>
        _host is WindowsTerminalHost { UsesConptyFocusProtocol: true } or SessionLink { Conpty: true };

    ValueTask IRestoredTerminalFocusTransport.SendRestoredFocusAsync(bool focused, ReadOnlyMemory<byte> report) =>
        SendAsync(_host switch
        {
            WindowsTerminalHost windows => windows.EncodeRestoredFocus(focused, report),
            SessionLink { Conpty: true } => WindowsTerminalHost.LiteralFocus(focused),
            _ => report,
        });

    public ValueTask ResizeAsync(int columns, int rows) =>
        Enqueue(new Request(null, columns, rows));

    internal ValueTask<bool> TrySendInputAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellation) =>
        TryEnqueue(new Request(bytes, 0, 0), cancellation);

    private ValueTask Enqueue(Request request)
    {
        var queued = TryEnqueue(request, CancellationToken.None);
        return queued.IsCompletedSuccessfully ? ValueTask.CompletedTask : new ValueTask(queued.AsTask());
    }

    private async ValueTask<bool> TryEnqueue(Request request, CancellationToken cancellation)
    {
        if (!CanAcceptInput) return false;
        using var stop = cancellation.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(_closing.Token, cancellation)
            : null;
        var token = stop?.Token ?? _closing.Token;
        try { await _requests.Writer.WriteAsync(request, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (ChannelClosedException) { return false; }
        return true;
    }

    private async Task ReadAsync(Application application, TerminalControl terminal, Action<TerminalSession, IOException> failed,
        Action<TerminalSession, int> exited, Action<TerminalSession>? leaderExited)
    {
        using var output = new OutputQueue(this, application.Dispatcher, terminal);
        var writeFailure = _writeFailure.Task.WaitAsync(CancellationToken.None);
        var completion = ReadToCompletionAsync();
        try
        {
            var first = await Task.WhenAny(writeFailure, completion).ConfigureAwait(false);
            if (first == writeFailure)
            {
                var failure = await writeFailure.ConfigureAwait(false);
                await RecordKnownLeaderExitAsync().ConfigureAwait(false);
                output.StopAccepting(() => Finish(() => failed(this, failure)));
                try { _ = await completion.ConfigureAwait(false); }
                catch (IOException) { }
                return;
            }

            int code = await completion.ConfigureAwait(false);
            if (!_closed)
            {
                application.Dispatcher.Post(() => Finish(() => exited(this, code)));
            }
        }
        catch (IOException failure)
        {
            await RecordKnownLeaderExitAsync().ConfigureAwait(false);
            if (!_closed)
            {
                application.Dispatcher.Post(() => Finish(() => failed(this, failure)));
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            await OutputQueue.DiscardAsync(_host.Output).ConfigureAwait(false);
        }
        catch (ObjectDisposedException) when (_closed) { }
        catch (Exception failure) when (failure is not StackOverflowException)
        {
            DetachAfterFault();
            TerminalFaults.ReportWorker(failure, "terminal reader");
            if (!_closed)
            {
                application.Dispatcher.Post(() => Finish(() => failed(this, new IOException("Reader failed.", failure))));
            }
        }

        async Task<int> ReadToCompletionAsync()
        {
            var leader = WatchLeaderAsync(application, leaderExited);
            await output.ReadAsync(_host.Output, _closing.Token).ConfigureAwait(false);
            await leader.ConfigureAwait(false);
            return await _host.Completion.WaitAsync(_closing.Token).ConfigureAwait(false);
        }

        void Finish(Action action)
        {
            if (_closed) { return; }
            terminal.CompleteOutput();
            action();
        }
    }

    private async Task WatchLeaderAsync(Application application, Action<TerminalSession>? exited)
    {
        try
        {
            int code = await _host.LeaderExit.WaitAsync(_closing.Token).ConfigureAwait(false);
            RecordLeaderExit(code);
            _requests.Writer.TryComplete();
            if (!_closed && exited is not null)
            {
                application.Dispatcher.Post(() => { if (!_closed) { exited(this); } });
            }
        }
        catch (IOException) { } // Completion reports the transport error once admitted output drains.
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (_closed) { }
    }

    private async Task RecordKnownLeaderExitAsync()
    {
        if (!_leaderEnded && _host.LeaderExit.IsCompletedSuccessfully)
        {
            RecordLeaderExit(await _host.LeaderExit.WaitAsync(CancellationToken.None).ConfigureAwait(false));
        }
    }

    private void RecordLeaderExit(int code)
    {
        _leaderExitCode = code;
        _leaderEnded = true;
    }

    private async Task WriteAsync()
    {
        try
        {
            await foreach (var request in _requests.Reader.ReadAllAsync(_closing.Token).ConfigureAwait(false))
            {
                if (_host.LeaderExit.IsCompletedSuccessfully) { break; }
                if (request.Data is { } data) { await _host.SendAsync(data, _closing.Token).ConfigureAwait(false); }
                else { await _host.ResizeAsync(request.Columns, request.Rows, _closing.Token).ConfigureAwait(false); }
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception failure) when (failure is not StackOverflowException)
        {
            if (failure is not (IOException or ObjectDisposedException or ExternalException))
            {
                DetachAfterFault();
                TerminalFaults.ReportWorker(failure, "terminal writer");
            }
            // Redirected input can close normally once the original client has exited.
            if (!_closed && !_host.LeaderExit.IsCompletedSuccessfully)
            {
                _writeFailure.TrySetResult(failure as IOException ?? new IOException(failure.Message, failure));
            }
        }
        finally { _requests.Writer.TryComplete(); }
    }

    private void DetachAfterFault()
    {
        // A broken worker is not an intentional tab close. Leave its owner available at next startup.
        if (_host is SessionLink link && !_closed) { link.Output.Dispose(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_closed) { return; }
        _closed = true;
        _requests.Writer.TryComplete();
        await _closing.CancelAsync().ConfigureAwait(false);
        await _host.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(_writer, _reader).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        _closing.Dispose();
    }

    private readonly record struct Request(ReadOnlyMemory<byte>? Data, int Columns, int Rows);
}
