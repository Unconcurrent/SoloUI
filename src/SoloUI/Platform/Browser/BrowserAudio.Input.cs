using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Diagnostics.CodeAnalysis;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserAudio
{
    private readonly Dictionary<int, WorkerInput> _workerInputs = [];
    private int _nextWorkerInput;

    private WorkerInput RegisterWorkerInput(AudioInputLease lease)
    {
        int id = ++_nextWorkerInput;
        var input = new WorkerInput(this, id, lease);
        _workerInputs.Add(id, input);
        return input;
    }

    [JSExport]
    internal static void ReadWorkerInput(int input, int request, int frames, double seek)
    {
        if (Instance._workerInputs.TryGetValue(input, out var source)) { _ = source.ReadAsync(request, frames, seek); }
    }

    [JSExport]
    internal static void CancelWorkerInput(int input, int request)
    {
        if (Instance._workerInputs.TryGetValue(input, out var source)) { source.Cancel(request); }
    }

    private sealed class WorkerInput(BrowserAudio owner, int id, AudioInputLease lease) : IDisposable
    {
        private readonly Dictionary<int, CancellationTokenSource> _requests = [];
        private readonly AudioCommandGate _gate = new();
        private bool _disposed;

        internal int Id => id;

        [SuppressMessage("Design", "CA1031", Justification = "Source failures must settle the worker read.")]
        internal async Task ReadAsync(int request, int frames, double seek)
        {
            if (_disposed) { return; }
            using var cancellation = new CancellationTokenSource();
            if (!_requests.TryAdd(request, cancellation)) { return; }
            var token = cancellation.Token;
            bool entered = false;
            try
            {
                await _gate.WaitAsync(token);
                entered = true;
                token.ThrowIfCancellationRequested();
                if (frames == 0)
                {
                    var position = await lease.SeekAsync(TimeSpan.FromSeconds(seek), token);
                    if (!token.IsCancellationRequested) { SubmitWorkerInput(id, request, null, position.TotalSeconds, 0, null); }
                }
                else
                {
                    if (frames is < 0 or > AudioInputFrames.Capacity)
                    {
                        throw new InvalidDataException("The worker requested too many PCM frames.");
                    }
                    int channels = lease.Format.Channels;
                    var samples = new float[frames * channels];
                    int count = await lease.ReadAsync(samples, token);
                    if ((uint)count > frames) { throw new InvalidDataException("The source returned an invalid PCM frame count."); }
                    if (!token.IsCancellationRequested)
                    {
                        var bytes = MemoryMarshal.AsBytes(samples.AsSpan(0, count * channels)).ToArray();
                        SubmitWorkerInput(id, request, bytes, count, 0, null);
                    }
                }
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                {
                    SubmitWorkerInput(id, request, null, 0, (int)BrowserAudioReply.ErrorCode(error), error.Message);
                }
            }
            finally
            {
                _requests.Remove(request);
                if (entered) { _gate.Release(); }
            }
        }

        internal void Cancel(int request)
        {
            if (_requests.TryGetValue(request, out var cancellation)) { cancellation.Cancel(); }
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            owner._workerInputs.Remove(id);
            ForgetWorkerInput(id);
            foreach (var cancellation in _requests.Values.ToArray()) { cancellation.Cancel(); }
        }
    }

    [JSImport("inputReply", "soloui-audio")]
    private static partial void SubmitWorkerInput(int input, int request, byte[]? samples, double value, int error, string? message);
    [JSImport("forgetInput", "soloui-audio")]
    private static partial void ForgetWorkerInput(int input);
}
