using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserAudioWorker
{
    private readonly Dictionary<int, TaskCompletionSource<InputReply>> _inputRequests = [];
    private int _nextInputRequest;

    [JSExport]
    internal static void ReceiveInput(int request, byte[]? bytes, double value, int error, string? message)
    {
        if (Current._inputRequests.TryGetValue(request, out var completion))
        {
            completion.TrySetResult(new(bytes, value, (BrowserAudioError)error, message));
        }
    }

    private async ValueTask<InputReply> RequestInputAsync(int input, int frames, double seek, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int request = ++_nextInputRequest;
        var completion = new TaskCompletionSource<InputReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _inputRequests.Add(request, completion);
        try
        {
            RequestInput(input, request, frames, seek);
            var result = await completion.Task.WaitAsync(token);
            if (BrowserAudioReply.ToException(result.Error, result.Message) is { } failure) { throw failure; }
            return result;
        }
        finally
        {
            _inputRequests.Remove(request);
            if (token.IsCancellationRequested) { CancelInput(input, request); }
        }
    }

    private readonly record struct InputReply(byte[]? Bytes, double Value, BrowserAudioError Error, string? Message);

    private sealed class WorkerPcmSource(BrowserAudioWorker host, int input, PcmFormat format, TimeSpan? duration,
        bool canSeek) : IPcmSource
    {
        public PcmFormat Format => format;
        public TimeSpan? Duration => duration;
        public bool CanSeek => canSeek;

        public async ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
        {
            var reply = await host.RequestInputAsync(input, samples.Length / format.Channels, 0, cancellationToken);
            int count = checked((int)reply.Value);
            if (reply.Bytes is { } bytes && bytes.Length == count * format.Channels * sizeof(float))
            {
                MemoryMarshal.Cast<byte, float>(bytes).CopyTo(samples.Span);
                return count;
            }
            throw new InvalidDataException("The browser supplied incomplete PCM frames.");
        }

        public async ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
        {
            var reply = await host.RequestInputAsync(input, 0, position.TotalSeconds, cancellationToken);
            return TimeSpan.FromSeconds(reply.Value);
        }

        public ValueTask DisposeAsync() => default;
    }

    [JSImport("requestInput", "soloui-audio-worker")]
    private static partial void RequestInput(int input, int request, int frames, double seek);
    [JSImport("cancelInput", "soloui-audio-worker")]
    private static partial void CancelInput(int input, int request);
}
