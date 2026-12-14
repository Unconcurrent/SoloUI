using System.Runtime.InteropServices.JavaScript;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserAudio
{
    private readonly Dictionary<int, WorkerPlayer> _workerPlayers = [];
    private int _nextPlayer;

    IAudioRemotePlayer? IAudioRemotePlayers.CreateRemotePlayer(Action<AudioRemoteSnapshot> changed) =>
        HasWorker() ? new WorkerPlayer(this, ++_nextPlayer, changed) : null;

    [JSExport]
    internal static void ReceivePlayer(int id, string message)
    {
        if (Instance._workerPlayers.TryGetValue(id, out var player)) { player.Publish(BrowserAudioReply.Parse(message)); }
    }

    [JSExport]
    internal static void WorkerPlayerLost(int id)
    {
        if (Instance._workerPlayers.TryGetValue(id, out var player)) { player.WorkerLost(); }
    }

    private sealed class WorkerPlayer(BrowserAudio owner, int id, Action<AudioRemoteSnapshot> changed) : IAudioRemotePlayer
    {
        private WorkerInput? _input;
        private BrowserAudioReply _last;
        private int _operation;
        private bool _connected;
        private bool _disposed;
        private bool _lost;

        public async ValueTask<AudioRemoteSnapshot?> LoadAsync(AudioInputLease input, CancellationToken token)
        {
            if (_lost) { await DisconnectAsync(); }
            if (!_connected)
            {
                if (!await ConnectPlayer(id, token)) { return null; }
                _connected = true;
                owner._workerPlayers.Add(id, this);
            }

            WorkerInput? callback = null;
            bool committed = false;
            try
            {
                int operation = ++_operation;
                using var cancellation = CancelWith(operation, token);
                string text;
                if (input.StreamAddress is { } address)
                {
                    token.ThrowIfCancellationRequested();
                    text = await LoadStreamPlayer(id, operation, address.AbsoluteUri);
                }
                else if (input.CopyEncodedMemory() is { } encoded)
                {
                    token.ThrowIfCancellationRequested();
                    text = await LoadEncodedPlayer(id, operation, encoded, input.Repeats);
                }
                else
                {
                    await input.OpenAsync(token);
                    var duration = await input.ReadDurationAsync(token);
                    token.ThrowIfCancellationRequested();
                    callback = owner.RegisterWorkerInput(input);
                    text = await LoadPcmPlayer(id, operation, callback.Id, input.Format.SampleRate,
                        input.Format.Channels, duration?.TotalSeconds ?? -1, input.CanSeek);
                }
                var reply = Decode(text);
                _input?.Dispose();
                _input = callback;
                committed = true;
                _last = reply;
                return reply.ReadSnapshot();
            }
            finally
            {
                if (!committed) { callback?.Dispose(); }
            }
        }

        private static async Task<bool> ConnectPlayer(int player, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var cancel = token.Register(() => CancelPlayer(player, 0));
            int connected = await OpenWorkerPlayer(player);
            token.ThrowIfCancellationRequested();
            if (connected == 0) { throw new AudioUnavailableException("The browser audio player could not open."); }
            return connected == 1;
        }

        public async ValueTask<AudioRemoteSnapshot> ExecuteAsync(AudioRemoteCommand command, double value, CancellationToken token)
        {
            RequireConnected();
            int operation = ++_operation;
            using var cancellation = CancelWith(operation, token);
            token.ThrowIfCancellationRequested();
            string result = await SendPlayer(id, operation, (int)command, value);
            var reply = Decode(result);
            if (reply.State == AudioPlaybackState.Empty)
            {
                _input?.Dispose();
                _input = null;
            }
            _last = reply;
            return reply.ReadSnapshot();
        }

        public void Change(AudioRemoteCommand command, double value)
        {
            if (_connected && !_lost && !_disposed) { ChangePlayer(id, (int)command, value); }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) { return; }
            _disposed = true;
            await DisconnectAsync();
        }

        private async ValueTask DisconnectAsync()
        {
            owner._workerPlayers.Remove(id);
            _input?.Dispose();
            _input = null;
            bool close = _connected && !_lost;
            _connected = false;
            _lost = false;
            if (close) { await CloseWorkerPlayer(id); }
        }

        internal void Publish(BrowserAudioReply reply)
        {
            _last = reply;
            changed(reply.ReadSnapshot());
        }

        internal void WorkerLost()
        {
            _lost = true;
            _input?.Dispose();
            _input = null;
            var reply = _last with
            {
                State = AudioPlaybackState.Failed,
                Error = BrowserAudioError.Unavailable,
                Message = "The browser audio worker retired.",
            };
            Publish(reply);
        }

        private void RequireConnected()
        {
            if (!_connected || _lost || _disposed) { throw new AudioUnavailableException("The browser audio worker retired."); }
        }

        private CancellationTokenRegistration CancelWith(int operation, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return token.Register(() => CancelPlayer(id, operation));
        }

        private static BrowserAudioReply Decode(string text)
        {
            var reply = BrowserAudioReply.Parse(text);
            if (BrowserAudioReply.ToException(reply.Error, reply.Message) is { } error) { throw error; }
            return reply;
        }
    }

    [JSImport("openPlayer", "soloui-audio")]
    private static partial Task<int> OpenWorkerPlayer(int player);
    [JSImport("loadStreamPlayer", "soloui-audio")]
    private static partial Task<string> LoadStreamPlayer(int player, int command, string address);
    [JSImport("loadEncodedPlayer", "soloui-audio")]
    private static partial Task<string> LoadEncodedPlayer(int player, int command, byte[] bytes, bool repeat);
    [JSImport("loadPcmPlayer", "soloui-audio")]
    private static partial Task<string> LoadPcmPlayer(int player, int command, int input, int rate, int channels,
        double duration, bool canSeek);
    [JSImport("sendPlayer", "soloui-audio")]
    private static partial Task<string> SendPlayer(int player, int command, int action, double value);
    [JSImport("changePlayer", "soloui-audio")]
    private static partial void ChangePlayer(int player, int action, double value);
    [JSImport("cancelPlayer", "soloui-audio")]
    private static partial void CancelPlayer(int player, int command);
    [JSImport("closePlayer", "soloui-audio")]
    private static partial Task CloseWorkerPlayer(int player);
}
