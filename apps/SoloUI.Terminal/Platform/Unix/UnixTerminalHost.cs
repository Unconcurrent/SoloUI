using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal.Platform.Unix;

internal sealed class UnixTerminalHost : ITerminalHost
{
    private readonly Process _process;
    private readonly Stream _input;
    private readonly TaskCompletionSource<int> _leaderExit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private UnixTerminalHost(Process process)
    {
        _process = process;
        _input = process.StandardInput.BaseStream;
        Output = process.StandardOutput.BaseStream;
        LeaderExit = _leaderExit.Task;
        Completion = ReadLifecycleAsync(process.StandardError);
    }

    internal static async ValueTask<UnixTerminalHost> StartAsync(int columns, int rows, string? executable,
        IReadOnlyList<string>? arguments, string? directory, CancellationToken cancellation)
    {
        string helper = Path.Combine(AppContext.BaseDirectory, "soloui-pty");
        string shell = executable ?? Environment.GetEnvironmentVariable("SHELL") ?? "/bin/sh";
        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = directory ?? "",
        };
        start.ArgumentList.Add("--lifecycle");
        start.ArgumentList.Add(columns.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(rows.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(shell);
        foreach (string argument in arguments ?? ["-i"]) { start.ArgumentList.Add(argument); }
        start.Environment["TERM"] = "xterm-256color";
        start.Environment["COLORTERM"] = "truecolor";
        var process = Process.Start(start) ?? throw new IOException("Could not start the PTY helper.");
        try
        {
            string? result = await ReadStartupResultAsync(process, cancellation).ConfigureAwait(false);
            if (result != "ready") { throw new IOException(result ?? "The PTY helper did not report command startup."); }
            return new UnixTerminalHost(process);
        }
        catch
        {
            try { if (!process.HasExited) { process.Kill(entireProcessTree: true); } }
            finally { process.Dispose(); }
            throw;
        }
    }

    private static async Task<string?> ReadStartupResultAsync(Process process, CancellationToken cancellation)
    {
        try
        {
            return await process.StandardError.ReadLineAsync(cancellation).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(5), cancellation).ConfigureAwait(false);
        }
        catch (TimeoutException failure) { throw new IOException("The PTY helper did not report command startup.", failure); }
    }

    public Stream Output { get; }
    public Task<int> LeaderExit { get; }
    public Task<int> Completion { get; }
    public int KeyboardFlagCeiling => TerminalParser.AllKeyboardFlags;

    private static async Task<int> WaitAsync(Process process)
    {
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode;
    }

    private async Task<int> ReadLifecycleAsync(StreamReader report)
    {
        try
        {
            string? line = await report.ReadLineAsync().ConfigureAwait(false);
            if (!int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out int code) || code > 255)
            {
                throw new IOException(line ?? "The PTY helper did not report the shell exit.");
            }
            _leaderExit.TrySetResult(code);
            line = await report.ReadLineAsync().ConfigureAwait(false);
            if (line != "drained")
            {
                throw new IOException(line ?? "The PTY helper stopped before its output drained.");
            }
            if (await WaitAsync(_process).ConfigureAwait(false) != code)
            {
                throw new IOException("The PTY helper reported an inconsistent exit status.");
            }
            return code;
        }
        catch (IOException failure)
        {
            _leaderExit.TrySetException(failure);
            throw;
        }
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellation)
    {
        while (!data.IsEmpty)
        {
            int length = Math.Min(data.Length, 65536);
            await SendFrame(1, data[..length], cancellation).ConfigureAwait(false);
            data = data[length..];
        }
    }

    public ValueTask ResizeAsync(int columns, int rows, CancellationToken cancellation)
    {
        byte[] payload = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, checked((ushort)columns));
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), checked((ushort)rows));
        return SendFrame(2, payload, cancellation);
    }

    private async ValueTask SendFrame(byte kind, ReadOnlyMemory<byte> payload, CancellationToken cancellation)
    {
        byte[] header = new byte[5];
        header[0] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), payload.Length);
        await _input.WriteAsync(header, cancellation).ConfigureAwait(false);
        await _input.WriteAsync(payload, cancellation).ConfigureAwait(false);
        await _input.FlushAsync(cancellation).ConfigureAwait(false);
    }

    [SuppressMessage("Usage", "VSTHRD003", Justification = "The helper status task uses only redirected pipes and the process wait.")]
    public async ValueTask DisposeAsync()
    {
        await _input.DisposeAsync().ConfigureAwait(false);
        try
        {
            _ = await WaitAsync(_process).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (!_process.HasExited) { _process.Kill(entireProcessTree: true); }
            _ = await WaitAsync(_process).ConfigureAwait(false);
        }
        finally
        {
            try { _ = await Completion.ConfigureAwait(false); }
            catch (IOException) { }
            await Output.DisposeAsync().ConfigureAwait(false);
            _process.Dispose();
        }
    }
}
